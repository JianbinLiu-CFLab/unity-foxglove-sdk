// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: MCAP indexed reader file-handle release after an invalid summary.

using System.IO;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    /// <summary>Verifies file ownership when opening an invalid MCAP.</summary>
    [Trait("Domain", "Mcap")]
    public sealed class McapIndexedReaderLifecycleTests
    {
        /// <summary>Opening a malformed MCAP releases the file even though initialization fails.</summary>
        [Fact]
        public void FailedIndexedOpenReleasesTheFileHandle()
        {
            var path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, "not an mcap");
                Assert.Throws<EndOfStreamException>(() =>
                {
                    using var reader = McapIndexedReader.OpenRead(path);
                });

                using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                Assert.True(exclusive.CanWrite);
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
