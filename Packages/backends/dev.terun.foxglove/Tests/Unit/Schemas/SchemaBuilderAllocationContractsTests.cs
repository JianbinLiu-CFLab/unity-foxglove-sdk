// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Schemas
// Purpose: Roslyn AST allocation guards for PointCloudPackedDataBuilder, schema registries, and protobuf builders.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    [Trait("Domain", "Schemas")]
    public sealed class SchemaBuilderAllocationContractsTests
    {
        [Fact]
        public void SchemaRegistryAndBuilderAllocationContractsHold()
        {
            var pcBuilderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/PointCloud/PointCloudPackedDataBuilder.cs");
            var layoutTypes = pcBuilderRoots
                .SelectMany(r => r.DescendantNodes().OfType<TypeDeclarationSyntax>())
                .Where(t => string.Equals(t.Identifier.ValueText, "PointCloudLayout", StringComparison.Ordinal))
                .ToArray();
            Assert.NotEmpty(layoutTypes);
            foreach (var layoutType in layoutTypes)
            {
                Assert.Empty(layoutType.DescendantNodes()
                    .OfType<ObjectCreationExpressionSyntax>()
                    .Where(o => o.Type is GenericNameSyntax gn
                                && string.Equals(gn.Identifier.ValueText, "List", StringComparison.Ordinal)
                                && gn.TypeArgumentList.Arguments.Any(a => string.Equals(a.ToString(), "PointCloudPackedField", StringComparison.Ordinal))));
            }
            RoslynNegativeContractAssert.AssertNoInvocation(layoutTypes, "ToArray",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "fields", StringComparison.Ordinal));

            var schemaRegRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Registry/ISchemaRegistry.cs");
            var makeKeyMethods = FindMethods(schemaRegRoots, "MakeKey");
            Assert.NotEmpty(makeKeyMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(makeKeyMethods, "NormalizeEncoding");

            var protoRegRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Registry/ProtobufSchemaRegistry.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(protoRegRoots, "OrderBy",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "neededFiles", StringComparison.Ordinal));

            var packMethods = pcBuilderRoots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "Pack", StringComparison.Ordinal)
                            && m.ParameterList.Parameters.Count == 3)
                .ToArray();
            Assert.NotEmpty(packMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(packMethods, "ToArray");

            var laserMethods = FindMethods(
                RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                    "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Builders/LaserScanMessageBuilder.cs"),
                "CreateProtobuf");
            Assert.NotEmpty(laserMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(laserMethods, "ToRequiredList");
            RoslynNegativeContractAssert.AssertNoInvocation(laserMethods, "ToListOrEmpty");

            var calMethods = FindMethods(
                RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                    "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Builders/CameraCalibrationMessageBuilder.cs"),
                "CreateProtobuf");
            Assert.NotEmpty(calMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(calMethods, "ToListOrEmpty");

            var imuBuilderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Builders/ImuMessageBuilder.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(imuBuilderRoots, "WriteLength",
                call => call.ArgumentList.Arguments.Count == 1
                        && TryGetIntLiteral(call.ArgumentList.Arguments[0].Expression, out var len)
                        && (len == 27 || len == 36));
        }

        private static MethodDeclarationSyntax[] FindMethods(IEnumerable<CompilationUnitSyntax> roots, string methodName)
            => roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal))
                .ToArray();

        private static bool TryGetIntLiteral(ExpressionSyntax expr, out int value)
        {
            value = 0;
            if (expr is LiteralExpressionSyntax lit
                && lit.IsKind(SyntaxKind.NumericLiteralExpression)
                && lit.Token.Value is int intVal)
            {
                value = intVal;
                return true;
            }
            return false;
        }
    }
}
