// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Shared/TerunServiceDtoValidation
// Purpose: Shared side labels for declarative TerunService DTO validation.

using System;

namespace Unity.FoxgloveSDK.Editor
{
    public enum TerunServiceDtoSide
    {
        Request,
        Response
    }

    public static class TerunServiceDtoSideExtensions
    {
        public static string ToRuleSide(this TerunServiceDtoSide side)
            => side switch
            {
                TerunServiceDtoSide.Request => TerunServiceDtoRules.RequestSide,
                TerunServiceDtoSide.Response => TerunServiceDtoRules.ResponseSide,
                _ => throw new ArgumentOutOfRangeException(nameof(side), side, "Unsupported TerunService DTO side.")
            };
    }
}
