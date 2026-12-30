// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Shared/TerunServiceDtoValidation
// Purpose: Shared DTO validation constants for declarative TerunService analyzers.

namespace Unity.FoxgloveSDK.Editor
{
    public static class TerunServiceDtoRules
    {
        public const int MaxDepth = 32;
        public const string WarningDiagnosticId = "TERUNSERVICE007";
        public const string CycleDiagnosticId = "TERUNSERVICE008";
        public const string DepthDiagnosticId = "TERUNSERVICE009";

        public const string RequestSide = "request";
        public const string ResponseSide = "response";

        public static string UnsupportedDiagnosticId(string side)
            => side == RequestSide ? "TERUNSERVICE003" : "TERUNSERVICE004";
    }
}
