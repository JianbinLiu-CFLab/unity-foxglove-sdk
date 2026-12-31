// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Certificates
// Purpose: Extracted from FoxgloveLocalDevCertificateGenerator.cs (BuiltInLocalDevCertificateBackend).

using System;
using UnityEngine;

namespace Unity.FoxgloveSDK.Editor
{
    /// <summary>Built-in local-development certificate backend using Unity/Mono APIs.</summary>
    internal sealed class BuiltInLocalDevCertificateBackend
    {
        public FoxgloveLocalDevCertificateResult Generate(
            FoxgloveLocalDevCertificateGenerator.GenerationContext context)
        {
            try
            {
                return new MonoSecurityLocalDevCertificateBackend().Generate(context);
            }
            catch (Exception ex) when (FoxgloveLocalDevCertificateGenerator.IsBuiltInUnavailableException(ex))
            {
                throw FoxgloveLocalDevCertificateGenerator.CreateBuiltInUnavailableException(ex);
            }
        }
    }
}
