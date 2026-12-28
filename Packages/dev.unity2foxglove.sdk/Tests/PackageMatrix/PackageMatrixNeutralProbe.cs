// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using Unity.FoxgloveSDK.Components;

namespace Unity2Foxglove.PackageMatrix
{
    internal static class PackageMatrixNeutralProbe
    {
        internal static TerunTransportId ParseProviderId(string value)
            => new TerunTransportId(value);

        internal static TerunTransportCapabilities PublishCapability =>
            TerunTransportCapabilities.Publish;
    }
}
