// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Utilities
// Purpose: Unity-free health policy for camera capture admission.

namespace Unity.FoxgloveSDK.Util
{
    /// <summary>
    /// Operator-selectable camera health admission mode.
    /// </summary>
    internal enum CameraPipelineHealthMode
    {
        Off = 0,
        Conservative = 1,
        Balanced = 2,
        Aggressive = 3
    }

    /// <summary>
    /// Reasons that explain why the shared camera health policy skipped capture.
    /// </summary>
    internal enum CameraPipelineHealthSkipReason
    {
        None = 0,
        ReadbackQueueFull,
        EncodeQueueFull,
        CompletedQueueFull,
        VideoOutputQueueFull,
        VideoInputQueueFull,
        PixelBudgetExceeded,
        RenderPressureCooldown
    }

    /// <summary>
    /// Input snapshot for camera capture admission.
    /// </summary>
    internal struct CameraPipelineHealthInput
    {
        public CameraPipelineHealthMode Mode { get; set; }
        public int PendingReadbacks { get; set; }
        public int MaxPendingReadbacks { get; set; }
        public int EncodeQueueDepth { get; set; }
        public int MaxEncodeQueueDepth { get; set; }
        public int CompletedQueueDepth { get; set; }
        public int MaxCompletedQueueDepth { get; set; }
        public int VideoOutputQueueDepth { get; set; }
        public int MaxVideoOutputQueueDepth { get; set; }
        public int VideoInputQueueDepth { get; set; }
        public int MaxVideoInputQueueDepth { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int MaxPixelsPerFrame { get; set; }
        public bool RenderPressureCooldownActive { get; set; }
    }

    /// <summary>
    /// Evaluation outcome for camera health admission.
    /// </summary>
    internal struct CameraPipelineHealthResult
    {
        public bool AllowCapture;
        public CameraPipelineHealthSkipReason SkipReason;
    }

    /// <summary>
    /// Pure policy that decides whether a camera capture should enter the render/readback path.
    /// </summary>
    internal static class CameraPipelineHealthPolicy
    {
        public static bool ShouldApplyJpegHealthGates(bool profileIsVideo, bool publishJpegOutput)
            => !profileIsVideo && publishJpegOutput;

        public static int ResolveMaxPixelsPerFrame(bool profileIsVideo, int maxPixelsPerFrame)
            => profileIsVideo ? 0 : maxPixelsPerFrame;

        public static CameraPipelineHealthResult Evaluate(CameraPipelineHealthInput input)
        {
            var maxReadbacks = PositiveOrDefault(input.MaxPendingReadbacks);
            if (input.PendingReadbacks >= maxReadbacks)
                return Skip(CameraPipelineHealthSkipReason.ReadbackQueueFull);

            if (input.MaxPixelsPerFrame > 0)
            {
                var width = PositiveOrDefault(input.Width);
                var height = PositiveOrDefault(input.Height);
                if ((long)width * height > input.MaxPixelsPerFrame)
                    return Skip(CameraPipelineHealthSkipReason.PixelBudgetExceeded);
            }

            if (input.Mode == CameraPipelineHealthMode.Off)
                return Allow();

            if (input.RenderPressureCooldownActive)
                return Skip(CameraPipelineHealthSkipReason.RenderPressureCooldown);

            if (QueueHasPressure(input.EncodeQueueDepth, input.MaxEncodeQueueDepth, input.Mode))
                return Skip(CameraPipelineHealthSkipReason.EncodeQueueFull);

            if (QueueHasPressure(input.CompletedQueueDepth, input.MaxCompletedQueueDepth, input.Mode))
                return Skip(CameraPipelineHealthSkipReason.CompletedQueueFull);

            if (QueueHasPressure(input.VideoOutputQueueDepth, input.MaxVideoOutputQueueDepth, input.Mode))
                return Skip(CameraPipelineHealthSkipReason.VideoOutputQueueFull);

            if (QueueHasPressure(input.VideoInputQueueDepth, input.MaxVideoInputQueueDepth, input.Mode))
                return Skip(CameraPipelineHealthSkipReason.VideoInputQueueFull);

            return Allow();
        }

        private static bool QueueHasPressure(int depth, int maxDepth, CameraPipelineHealthMode mode)
        {
            var max = PositiveOrDefault(maxDepth);
            if (depth >= max)
                return true;

            if (mode == CameraPipelineHealthMode.Aggressive)
                return false;

            if (mode == CameraPipelineHealthMode.Conservative)
                return depth > 0;

            var balancedPressureThreshold = PositiveOrDefault((max + 1) / 2);
            return depth >= balancedPressureThreshold;
        }

        // Inspector values are clamped by Unity, but tests and stale serialized
        // scenes can still feed zero or negative limits into this pure policy.
        private static int PositiveOrDefault(int value)
            => value > 0 ? value : 1;

        private static CameraPipelineHealthResult Allow()
            => new CameraPipelineHealthResult
            {
                AllowCapture = true,
                SkipReason = CameraPipelineHealthSkipReason.None
            };

        private static CameraPipelineHealthResult Skip(CameraPipelineHealthSkipReason reason)
            => new CameraPipelineHealthResult
            {
                AllowCapture = false,
                SkipReason = reason
            };
    }
}
