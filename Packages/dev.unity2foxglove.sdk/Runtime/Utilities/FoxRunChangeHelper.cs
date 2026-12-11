// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Utilities
// Purpose: Shared change-detection helpers used by generated FoxRun code.

using System;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>
    /// Shared change-detection helpers used by generated FoxRun code.
    /// Replaces the per-class __foxrun_float_changed / __foxrun_double_changed
    /// inline methods previously emitted by FoxgloveSourceEmitter.
    /// NaN semantics: two NaN values compare as equal (no change).
    /// </summary>
    public static class FoxRunChangeHelper
    {
        /// <summary>
        /// Returns true when <paramref name="current"/> differs from
        /// <paramref name="last"/> by more than <paramref name="epsilon"/>.
        /// Two NaN values compare as equal (no change).
        /// </summary>
        public static bool FloatChanged(float current, float last, float epsilon)
        {
            if (float.IsNaN(current) || float.IsNaN(last))
                return !(float.IsNaN(current) && float.IsNaN(last));
            if (float.IsNaN(epsilon) || float.IsInfinity(epsilon) || epsilon < 0f)
                epsilon = 0f;
            return Math.Abs(current - last) > epsilon;
        }

        /// <summary>
        /// Returns true when <paramref name="current"/> differs from
        /// <paramref name="last"/> by more than <paramref name="epsilon"/>.
        /// Two NaN values compare as equal (no change).
        /// </summary>
        public static bool DoubleChanged(double current, double last, double epsilon)
        {
            if (double.IsNaN(current) || double.IsNaN(last))
                return !(double.IsNaN(current) && double.IsNaN(last));
            if (double.IsNaN(epsilon) || double.IsInfinity(epsilon) || epsilon < 0d)
                epsilon = 0d;
            return Math.Abs(current - last) > epsilon;
        }
    }
}
