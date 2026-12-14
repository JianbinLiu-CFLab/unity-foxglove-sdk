// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Packages/dev.unity2foxglove.rerun/Runtime/Diagnostics
// Purpose: Provides a stable provider diagnostic identity.

namespace Unity.FoxgloveSDK.Rerun
{
    public static class RerunProviderDiagnostics
    {
        public const string ProviderId = "unity2foxglove.rerun";
        public const string SubscribeUnsupported = "RERUN_SUBSCRIBE_UNSUPPORTED";
        public const string ScalarOnly = "RERUN_P1_SCALAR_ONLY";
    }
}
