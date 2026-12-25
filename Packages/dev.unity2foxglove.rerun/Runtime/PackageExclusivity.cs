// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime
// Purpose: Stops compilation when the mutually exclusive Foxglove SDK is installed in the same project.

#if UNITY2FOXGLOVE_SDK_INSTALLED
#error Unity2Foxglove SDK (dev.unity2foxglove.sdk) and Unity2Rerun SDK (dev.unity2foxglove.rerun) cannot be installed in the same project. Remove one of them in Window > Package Manager.
#endif
