// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.SourceGenerators;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed class TerunBoundaryContractsTests
    {
        [Fact]
        public void TerunAttributesExposeExpectedTargetsAndDefaults()
        {
            var msgUsage = typeof(TerunMessageAttribute).GetCustomAttribute<AttributeUsageAttribute>();
            Assert.NotNull(msgUsage);
            Assert.Equal(AttributeTargets.Class, msgUsage.ValidOn);
            Assert.False(msgUsage.AllowMultiple);

            var fieldUsage = typeof(TerunFieldAttribute).GetCustomAttribute<AttributeUsageAttribute>();
            Assert.NotNull(fieldUsage);
            Assert.Equal(AttributeTargets.Field | AttributeTargets.Property, fieldUsage.ValidOn);

            var terunAttr = new TerunAttribute("/demo/topic");
            Assert.Equal(-1f, terunAttr.Hz);

            var fieldInfo = new TerunSchemaFieldInfo("value", "_value", "field", "float32", false, false, aggregate: true, protobufFieldNumber: 1);
            Assert.True(fieldInfo.Aggregate);
        }

        [Fact]
        public void DescriptorCarrierEmitterEmitsReadonlyConcatField()
        {
            var emitted = TerunDescriptorCarrierEmitter.ChunkedDescriptorCarrierSource("abc");
            Assert.Contains("public static readonly string DescriptorJson = string.Concat(", emitted, StringComparison.Ordinal);
            Assert.DoesNotContain("public static string DescriptorJson => string.Concat(", emitted, StringComparison.Ordinal);
        }

        [Fact]
        public void InputHubAndManagerCatalogEnforceFrozenPolicyBoundaries()
        {
            EnforceInputHubDispatchNoEnableTerunInbound();
            EnforceManagerCatalogSnapshotNoLegacyPolicyReads();
        }

        internal static void EnforceInputHubDispatchNoEnableTerunInbound()
        {
            var hubRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveInputHub.cs");
            var dispatchMethods = hubRoots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "OnClientMessage"))
                .ToArray();
            Assert.NotEmpty(dispatchMethods);
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(dispatchMethods, "EnableTerunInbound");
            RoslynNegativeContractAssert.AssertNoMemberAccess(dispatchMethods, "EnableTerunInbound");
        }

        internal static void EnforceManagerCatalogSnapshotNoLegacyPolicyReads()
        {
            var roots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunSubscriptionCatalog.cs");
            var handlers = roots
                .SelectMany(r => RoslynNegativeContractAssert.FindMethodsByName(r, "HandleTerunSubscriptionCatalogRequest"))
                .ToArray();
            Assert.NotEmpty(handlers);
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                handlers,
                "DefaultSubscribeRateHz",
                node => node is MemberAccessExpressionSyntax m && string.Equals(m.Expression.ToString(), "subscriptionPolicy", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                handlers,
                "DefaultSource",
                node => node is MemberAccessExpressionSyntax m && string.Equals(m.Expression.ToString(), "subscriptionPolicy", StringComparison.Ordinal));
            RoslynNegativeContractAssert.AssertNoIdentifierDeclarationOrReference(handlers, "_defaultTerunSubscriptionSource");
        }
    }
}
