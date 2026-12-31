// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Mcap/Reader
// Purpose: Extracted from McapStrictValidator.cs (McapStrictValidationOptions).

using System;
using Unity.FoxgloveSDK.Util;

namespace Unity.FoxgloveSDK.IO
{
    /// <summary>Options for <see cref="McapStrictValidator"/>.</summary>
    public sealed class McapStrictValidationOptions
    {
        /// <summary>Validate every non-zero data, chunk, attachment, and summary CRC.</summary>
        public bool ValidateCrcs = true;

        /// <summary>
        /// Reject trailing fields not defined by the current MCAP record
        /// version. Disable this only when structural validation must remain
        /// forward-compatible with additive record fields.
        /// </summary>
        public bool RequireCurrentVersionRecordLengths = true;

        /// <summary>Maximum accepted top-level record content size.</summary>
        public ulong RecordSizeLimit = McapReader.DefaultRecordSizeLimit;

        /// <summary>Maximum accepted uncompressed Chunk records payload size.</summary>
        public ulong ChunkUncompressedSizeLimit = McapReader.DefaultChunkUncompressedSizeLimit;

        /// <summary>Maximum cumulative summary section size.</summary>
        public ulong SummarySizeLimit = McapReader.DefaultSummarySizeLimit;

        /// <summary>Maximum number of Chunk validation states retained during one validation.</summary>
        public int MaxValidatedChunks = 100000;
    }
}
