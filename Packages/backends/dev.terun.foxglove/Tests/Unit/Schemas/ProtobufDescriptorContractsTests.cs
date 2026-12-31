// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    [Trait("Domain", "Schemas")]
    public sealed class ProtobufDescriptorContractsTests
    {
        [Fact]
        public void ProtobufDescriptorAndManifestContractsHold()
        {
            var schemas = ParseCSharp(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Generated/Descriptors/FoxgloveSchemas.cs");
            Assert.Contains(
                schemas.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => HasExactMods(f, SyntaxKind.PublicKeyword, SyntaxKind.StaticKeyword, SyntaxKind.ReadOnlyKeyword)
                    && f.Declaration.Type.ToString() == "byte[]"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "FileDescriptorSetData"
                        && (v.Initializer?.Value.ToString().StartsWith("System.Convert.FromBase64String", StringComparison.Ordinal) ?? false)));

            var protoReg = ParseCSharp(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Registry/ProtobufSchemaRegistry.cs");
            var regAll = SingleMethod(protoReg, "RegisterAll");
            Assert.Contains(
                regAll.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "RawContent" && a.Right.ToString() == "kv.Value.Bytes");
            var getFds = protoReg.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "GetFileDescriptorSet"
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].Type?.ToString() == "string");
            Assert.True(HasExactMods(getFds, SyntaxKind.PublicKeyword));
            Assert.Equal("byte[]", getFds.ReturnType.ToString());
            var fdsParam = Assert.Single(getFds.ParameterList.Parameters);
            Assert.Equal("string", fdsParam.Type?.ToString());
            Assert.Equal("schemaName", fdsParam.Identifier.ValueText);
            Assert.Empty(fdsParam.Modifiers);
            var buildMap = SingleMethod(protoReg, "BuildDescriptorMap");
            Assert.Contains(
                buildMap.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "neededFiles" && v.Initializer?.Value.ToString() == "new List<string>()");
            Assert.Contains(
                buildMap.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "CollectDependencies"
                    && i.ArgumentList.Arguments.Count == 4
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "file.Name"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "fileMap"
                    && i.ArgumentList.Arguments[2].Expression.ToString() == "new HashSet<string>()"
                    && i.ArgumentList.Arguments[3].Expression.ToString() == "neededFiles");

            var manifestBuilder = ParseCSharp(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/SchemaManifest/Unity2FoxgloveSchemaManifestBuilder.cs");
            var buildProtoSec = SingleMethod(manifestBuilder, "BuildProtobufRegistrySection");
            Assert.Contains(
                buildProtoSec.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "FoxgloveSchemas.FileDescriptorSetSha256");
            Assert.Contains(
                buildProtoSec.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "descriptorData"
                    && v.Initializer?.Value.ToString() == "FoxgloveSchemas.FileDescriptorSetData");
            Assert.Contains(
                buildProtoSec.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.ToString() == "descriptorData == null || descriptorData.Length == 0");
        }

        [Fact]
        public void ProtobufBuildersAndLegacyVideoContractsHold()
        {
            var schemaReg = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Registry/ProtobufSchemaRegistry.cs");
            Assert.Contains(schemaReg.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "stack"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "new Stack<DependencyFrame>()");
            Assert.True(HasCall(schemaReg, "ordered.Add", "frame.FileName"));

            var legacyVideo = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxgloveCompressedVideoCameraPublisher.cs");
            Assert.Contains(legacyVideo.DescendantNodes().OfType<AttributeSyntax>(),
                a => a.Name.ToString() == "Obsolete"
                    && a.ArgumentList != null
                    && a.ArgumentList.Arguments.Count == 2
                    && ExtractString(a.ArgumentList.Arguments[0].Expression) == "Use FoxgloveCameraPublisher with CameraOutputMode.H264Ffmpeg."
                    && a.ArgumentList.Arguments[1].Expression.IsKind(SyntaxKind.FalseLiteralExpression));

            var laser = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Builders/LaserScanMessageBuilder.cs");
            var laserCreate = laser.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "CreateProtobuf" && m.ReturnType.ToString() == "Foxglove.LaserScan");
            Assert.True(HasCall(laserCreate, "ToRequiredReadOnlyList"));
            Assert.True(HasCall(laserCreate, "ToReadOnlyListOrEmpty"));

            var packTree = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/PointCloud/PointCloudPackedDataBuilder.cs");
            var pack = packTree.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "Pack" && m.ParameterList.Parameters.Count == 3);
            Assert.Contains(pack.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(),
                a => a.Type.ToString() == "byte[capacity]");
            Assert.Contains(pack.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "MemoryStream"
                    && o.ArgumentList != null
                    && o.ArgumentList.Arguments.Count == 5
                    && o.ArgumentList.Arguments[0].ToString() == "data"
                    && o.ArgumentList.Arguments[1].ToString() == "0"
                    && o.ArgumentList.Arguments[2].ToString() == "capacity"
                    && o.ArgumentList.Arguments[3].ToString() == "true"
                    && o.ArgumentList.Arguments[4].ToString() == "true");

            var cal = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Builders/CameraCalibrationMessageBuilder.cs");
            var calCreate = cal.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "CreateProtobuf" && m.ReturnType.ToString() == "Foxglove.CameraCalibration");
            Assert.True(HasCall(calCreate, "ToReadOnlyListOrEmpty"));

            var factory = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/DataLoader/McapFoxgloveProtobufDecoderFactory.cs");
            Assert.NotNull(FindFieldDeclarator(factory, "s_parserCache"));
            Assert.True(HasCall(factory, "s_parserCache.GetOrAdd"));

            var imuBuilder = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Builders/ImuMessageBuilder.cs");
            Assert.True(HasCall(imuBuilder, "ComputeDoubleMessagePayloadSize"));
        }

        [Fact]
        public void SchemaRegistryAndRawImageContractsHold()
        {
            var schemaReg = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Registry/ISchemaRegistry.cs");
            Assert.Contains(
                schemaReg.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Modifiers.Any(SyntaxKind.ReadOnlyKeyword)
                    && f.Declaration.Type.ToString() == "object"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_gate"));
            Assert.Contains(
                schemaReg.DescendantNodes().OfType<LockStatementSyntax>(),
                l => l.Expression.ToString() == "_gate");

            var rawImg = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Camera/SensorRawImageFrame.cs");
            Assert.Contains(
                rawImg.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "string.Equals"
                    && i.ArgumentList.Arguments.Count == 3
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "encoding"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "\"rgb8\""
                    && i.ArgumentList.Arguments[2].Expression.ToString() == "StringComparison.Ordinal");
        }

        private static string ExtractString(ExpressionSyntax expr)
            => expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression)
                ? lit.Token.ValueText
                : null;

        private static bool HasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
        {
            var actual = member.Modifiers.Select(m => m.Kind()).OrderBy(k => k).ToArray();
            return actual.SequenceEqual(expected.OrderBy(k => k));
        }

        private static MethodDeclarationSyntax SingleMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);

        private static VariableDeclaratorSyntax FindFieldDeclarator(SyntaxNode root, string name)
            => root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);

        private static bool HasCall(SyntaxNode root, string expressionText, params string[] expectedArgs)
            => root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText
                    && (expectedArgs.Length == 0
                        || (i.ArgumentList.Arguments.Count == expectedArgs.Length
                            && expectedArgs.Select((arg, idx) => i.ArgumentList.Arguments[idx].ToString() == arg).All(ok => ok))));

        private static CompilationUnitSyntax ParseCSharp(string relativePath, params string[] preprocessorSymbols)
        {
            var fullPath = Path.Combine(TestRepoRootLocator.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

    }
}
