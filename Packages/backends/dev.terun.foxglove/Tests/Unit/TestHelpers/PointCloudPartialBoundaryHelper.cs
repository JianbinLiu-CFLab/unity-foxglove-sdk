// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/TestHelpers
// Purpose: Shared partial-boundary assertion helper for FoxglovePointCloudPublisher diagnostics.

using System;
using System.Linq;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.TestHelpers
{
    /// <summary>
    /// Shared AST boundary check ensuring PointCloud diagnostic logging stays in its diagnostics partial.
    /// </summary>
    internal static class PointCloudPartialBoundaryHelper
    {
        /// <summary>
        /// Verifies that PointCloud diagnostic logging lives in the dedicated diagnostics partial
        /// and never in the core publisher file.
        /// </summary>
        public static void EnforcePointCloudDiagnosticsPartialBoundary()
        {
            var coreRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.cs");
            foreach (var root in coreRoots)
            {
                Assert.Empty(RoslynNegativeContractAssert.FindMethodsByName(root, "LogPointCloudDiagnosticMessage"));
            }

            var diagnosticsRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Diagnostics.cs");
            Assert.NotEmpty(
                diagnosticsRoots.SelectMany(root =>
                    RoslynNegativeContractAssert.FindMethodsByName(root, "LogPointCloudDiagnosticMessage")));
        }
    }
}
