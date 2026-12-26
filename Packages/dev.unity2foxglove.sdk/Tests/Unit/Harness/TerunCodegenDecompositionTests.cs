// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "170B")]
    [Trait("Domain", "Terun")]
    public sealed class TerunCodegenDecompositionTests
    {
        [Fact]
        public void TerunCodeGeneratorDelegatesScannerValidatorAndMemberData()
        {
            var codegen = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/Terun/TerunCodeGenerator.cs");

            Assert.DoesNotContain("public sealed class MemberData", codegen, StringComparison.Ordinal);
            Assert.DoesNotContain("private static TerunAndServiceScanResult ScanTerunMembersAndServices", codegen, StringComparison.Ordinal);
            Assert.DoesNotContain("private static List<TerunServiceSourceEmitter.ServiceMethod> ScanServiceType", codegen, StringComparison.Ordinal);
            Assert.DoesNotContain("private static void ValidateServiceMethod", codegen, StringComparison.Ordinal);
        }

        [Fact]
        public void AssemblyScannerSharesLoadedComponentTraversalAcrossScanVariants()
        {
            var scanner = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/Terun/TerunAssemblyScanner.cs");
            const string traversal = "private static void VisitLoadedTerunComponentTypes";

            var combinedScan = TestSources.Slice(
                scanner,
                "private static TerunAndServiceScanResult ScanTerunMembersAndServices",
                "private static TerunScanResult ScanTerunMembers");
            var memberScan = TestSources.Slice(
                scanner,
                "private static TerunScanResult ScanTerunMembers",
                traversal);

            Assert.DoesNotContain("AppDomain.CurrentDomain.GetAssemblies()", combinedScan, StringComparison.Ordinal);
            Assert.DoesNotContain("AppDomain.CurrentDomain.GetAssemblies()", memberScan, StringComparison.Ordinal);
        }
    }
}
