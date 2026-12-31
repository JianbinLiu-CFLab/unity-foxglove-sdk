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
using System;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    [Trait("Domain", "Schemas")]
    public sealed class ManifestSchemaContractsTests
    {
        [Fact]
        public void ManifestFirstPublishMoveParticipatesInRetryBoundary()
        {
            var root = CSharpSyntaxTree.ParseText(TestSources.Text(
                    "Packages/backends/dev.terun.foxglove/Editor/Shared/SchemaManifest/Unity2FoxgloveSchemaManifestWriter.cs"))
                .GetCompilationUnitRoot();
            var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(candidate => candidate.Identifier.ValueText == "ReplaceFile");
            var firstMove = method.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(invocation => invocation.Expression.ToString() == "File.Move");

            Assert.True(firstMove.Ancestors().Any(ancestor => ancestor is TryStatementSyntax));
        }

        [Fact]
        public void ManifestSectionHashWritersRejectNullSectionsByName()
        {
            Assert.Equal("section", Assert.Throws<ArgumentNullException>(
                () => Unity2FoxgloveSchemaManifestJsonWriter.WriteTerunSectionHashInput(null)).ParamName);
            Assert.Equal("section", Assert.Throws<ArgumentNullException>(
                () => Unity2FoxgloveSchemaManifestJsonWriter.WriteProtobufRegistrySectionHashInput(null)).ParamName);
            Assert.Equal("section", Assert.Throws<ArgumentNullException>(
                () => Unity2FoxgloveSchemaManifestJsonWriter.WriteSdkTypedPublishersSectionHashInput(null)).ParamName);
        }
    }
}
