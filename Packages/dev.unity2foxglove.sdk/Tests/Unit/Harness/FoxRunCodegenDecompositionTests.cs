// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "170B")]
    [Trait("Domain", "FoxRun")]
    public sealed class FoxRunCodegenDecompositionTests
    {
        [Fact]
        public void FoxrunCodeGeneratorDelegatesScannerValidatorAndMemberData()
        {
            var codegen = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunCodeGenerator.cs");

            Assert.DoesNotContain("public sealed class MemberData", codegen, StringComparison.Ordinal);
            Assert.DoesNotContain("private static FoxRunAndServiceScanResult ScanFoxRunMembersAndServices", codegen, StringComparison.Ordinal);
            Assert.DoesNotContain("private static List<FoxServiceSourceEmitter.ServiceMethod> ScanServiceType", codegen, StringComparison.Ordinal);
            Assert.DoesNotContain("private static void ValidateServiceMethod", codegen, StringComparison.Ordinal);
        }

        [Fact]
        public void AssemblyScannerSharesLoadedComponentTraversalAcrossScanVariants()
        {
            var scanner = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunAssemblyScanner.cs");
            const string traversal = "private static void VisitLoadedFoxRunComponentTypes";

            var combinedScan = TestSources.Slice(
                scanner,
                "private static FoxRunAndServiceScanResult ScanFoxRunMembersAndServices",
                "private static FoxRunScanResult ScanFoxRunMembers");
            var memberScan = TestSources.Slice(
                scanner,
                "private static FoxRunScanResult ScanFoxRunMembers",
                traversal);

            Assert.DoesNotContain("AppDomain.CurrentDomain.GetAssemblies()", combinedScan, StringComparison.Ordinal);
            Assert.DoesNotContain("AppDomain.CurrentDomain.GetAssemblies()", memberScan, StringComparison.Ordinal);
        }
    }
}
