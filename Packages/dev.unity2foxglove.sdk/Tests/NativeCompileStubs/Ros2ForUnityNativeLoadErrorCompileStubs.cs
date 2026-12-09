// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;

namespace ROS2
{
    public class UnsatisfiedLinkException : Exception
    {
        public UnsatisfiedLinkException(string message) : base(message) { }
    }

    public class UnsatisfiedLinkError : UnsatisfiedLinkException
    {
        public UnsatisfiedLinkError(string message) : base(message) { }
    }

    public enum NativeLibraryLoadStage
    {
        Probe,
        Load,
        Identity
    }

    public class NativeLibraryLoadError : UnsatisfiedLinkError
    {
        public NativeLibraryLoadError(string candidatePath, NativeLibraryLoadStage stage, int win32Error)
            : base(candidatePath)
        {
            CandidatePath = candidatePath;
            Stage = stage;
            Win32Error = win32Error;
        }

        public string CandidatePath { get; }
        public NativeLibraryLoadStage Stage { get; }
        public int Win32Error { get; }
    }
}
#endif
