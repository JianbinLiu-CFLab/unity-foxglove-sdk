// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Rrd/Reading
// Purpose: Sets how much a recording reader may load at once and how it treats damaged files.

#nullable enable

using System.IO;

namespace Unity.RerunSDK.IO.Rrd
{
    /// <summary>Limits of the recording readers. Sizes are checked before memory is allocated.</summary>
    internal sealed class RrdReadOptions
    {
        /// <summary>Largest message of the file, usually one chunk.</summary>
        internal long MaximumMessageBytes { get; set; } = 256L * 1024 * 1024;

        /// <summary>Largest chunk or index after decompression.</summary>
        internal long MaximumUncompressedBytes { get; set; } = 512L * 1024 * 1024;

        internal long MaximumFooterBytes { get; set; } = 256L * 1024 * 1024;

        internal int MaximumRowsPerChunk { get; set; } = 1_000_000;

        /// <summary>Chunks that a query over a time range needs at once, because their times overlap.</summary>
        internal long MaximumOpenBytes { get; set; } = 1024L * 1024 * 1024;

        /// <summary>Throws where the readers otherwise continue with a warning: a cut file or a wrong index.</summary>
        internal bool Strict { get; set; }
    }
    /// <summary>A part of the recording exceeds one of the RrdReadOptions.</summary>
    internal sealed class RrdLimitException : IOException
    {
        internal RrdLimitException(string message) : base(message)
        {
        }
    }
}
