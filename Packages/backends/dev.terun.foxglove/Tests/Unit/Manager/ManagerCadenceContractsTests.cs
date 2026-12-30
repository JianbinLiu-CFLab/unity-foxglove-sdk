// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Manager
// Purpose: Roslyn AST contracts for FoxgloveManager publish cadence diagnostics and provider neutrality.

using System;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Manager
{
    [Trait("Domain", "Manager")]
    public sealed class ManagerCadenceContractsTests
    {
        [Fact]
        public void CadenceDiagnosticsAndProviderBoundaryContractsHold()
        {
            var managerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.cs");
            var diagnosticsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Diagnostics.cs");
            foreach (var root in managerRoots.Concat(diagnosticsRoots))
            {
                Assert.Empty(root.DescendantNodes()
                    .OfType<ClassDeclarationSyntax>()
                    .Where(c => string.Equals(c.Identifier.ValueText, "PublishCadenceDiagnostics", StringComparison.Ordinal)));
            }

            RoslynNegativeContractAssert.AssertNoInvocation(diagnosticsRoots, "SetStackTraceLogType",
                call => call.Expression is MemberAccessExpressionSyntax m
                        && string.Equals(m.Expression.ToString(), "Application", StringComparison.Ordinal));

            var publishingRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                    "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Publishing.cs")
                .Concat(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                    "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Publishing.MessagePack.cs"))
                .Concat(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                    "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunPublishing.cs"))
                .ToArray();
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(publishingRoots, "PublishRos2");
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(publishingRoots, "PublishRos2BridgeCdr");

            var providerRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunTransportProviders.cs");
            RoslynNegativeContractAssert.AssertNoInvocation(providerRoots, "RecordPublishCadence");
        }
    }
}
