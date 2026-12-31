// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Unity.FoxgloveSDK.Utilities;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    [Trait("Domain", "Ros2ForUnity")]
    public sealed class NativeCleanupRetryTests
    {
        [Fact]
        public void NativeCleanupRetainsOwnerAfterInjectedFailure()
        {
            var handle = new object();
            var attempts = 0;

            Assert.False(RetryableNativeCleanup.TryRemove(
                ref handle,
                _ =>
                {
                    attempts++;
                    if (attempts == 1)
                        throw new InvalidOperationException("injected");
                },
                _ => { }));
            Assert.NotNull(handle);

            Assert.True(RetryableNativeCleanup.TryRemove(ref handle, _ => attempts++, _ => { }));
            Assert.Null(handle);
            Assert.Equal(2, attempts);
        }
    }
}
