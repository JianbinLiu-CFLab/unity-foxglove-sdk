// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Experimental/OpenH264
// Purpose: Extracted from OpenH264ProbeSidecar.cs (OpenH264ProbeSidecarOptions).

using System;
using System.IO;

public sealed class OpenH264ProbeSidecarOptions
{
    public const int MaxDimension = 4096;
    public const int MaxFrameBytes = 32 * 1024 * 1024;

    public string HelperExecutablePath { get; set; } = "";
    public string OpenH264DllPath { get; set; } = "";
    public int Width { get; set; } = 640;
    public int Height { get; set; } = 480;
    public int FrameRate { get; set; } = 30;
    public int BitrateKbps { get; set; } = 4000;
    public int KeyframeInterval { get; set; } = 30;
    public int MaxInputQueue { get; set; } = 2;
    public int MaxOutputQueue { get; set; } = 4;

    public int FrameByteCount
    {
        get
        {
            return TryComputeFrameByteCount(Width, Height, out var frameByteCount, out _)
                ? frameByteCount
                : 0;
        }
    }

    public bool Validate(out string error)
    {
        if (string.IsNullOrWhiteSpace(HelperExecutablePath))
        {
            error = "OpenH264 helper executable path is empty.";
            return false;
        }

        if (!File.Exists(HelperExecutablePath))
        {
            error = "OpenH264 helper executable does not exist: " + HelperExecutablePath;
            return false;
        }

        if (RequiresExplicitOpenH264Dll)
        {
            if (string.IsNullOrWhiteSpace(OpenH264DllPath))
            {
                error = "OpenH264 DLL path is empty.";
                return false;
            }

            if (!File.Exists(OpenH264DllPath))
            {
                error = "OpenH264 DLL does not exist: " + OpenH264DllPath;
                return false;
            }
        }

        if (Width <= 0 || Height <= 0 || (Width % 2) != 0 || (Height % 2) != 0)
        {
            error = "OpenH264 helper requires positive even width and height.";
            return false;
        }

        if (!TryComputeFrameByteCount(Width, Height, out _, out error))
            return false;

        if (FrameRate <= 0 || BitrateKbps <= 0 || KeyframeInterval <= 0)
        {
            error = "OpenH264 helper requires positive frame rate, bitrate, and keyframe interval.";
            return false;
        }

        if (MaxInputQueue <= 0 || MaxOutputQueue <= 0)
        {
            error = "OpenH264 helper queue sizes must be positive.";
            return false;
        }

        error = "";
        return true;
    }

    public static bool TryComputeFrameByteCount(int width, int height, out int frameByteCount, out string error)
    {
        frameByteCount = 0;
        if (width <= 0 || height <= 0 || (width % 2) != 0 || (height % 2) != 0)
        {
            error = "OpenH264 helper requires positive even width and height.";
            return false;
        }

        if (width > MaxDimension || height > MaxDimension)
        {
            error = $"OpenH264 probe dimensions must be <= {MaxDimension}x{MaxDimension}.";
            return false;
        }

        var pixels = (long)width * height;
        var bytes = pixels * 3 / 2;
        if (bytes > MaxFrameBytes)
        {
            error = $"OpenH264 probe I420 frame budget exceeded ({bytes} bytes > {MaxFrameBytes} bytes).";
            return false;
        }

        frameByteCount = (int)bytes;
        error = "";
        return true;
    }

    private static bool RequiresExplicitOpenH264Dll
    {
        get
        {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            return true;
#else
            return Path.DirectorySeparatorChar == '\\';
#endif
        }
    }
}
