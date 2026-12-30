// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Sensors
// Purpose: PointCloudOutputProfile unknown output mode fail-closed test.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Sensors
{
    [Trait("Domain", "Sensors")]
    public sealed class PointCloudOutputModeTests
    {
        [Fact]
                public void UnknownPointCloudOutputModeFailsClosed()
                {
                    Assert.Throws<ArgumentOutOfRangeException>(
                        () => PointCloudOutputProfile.ForMode((PointCloudOutputMode)999));
                }
    }
}
