// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Mcap
// Purpose: Extracted from McapStreamingReader.cs (McapStreamingReadResult).

using System;
using System.Collections.Generic;
using Unity.FoxgloveSDK.Util;

namespace Unity.FoxgloveSDK.IO
{
    /// <summary>
    /// Result returned by <see cref="McapStreamingReader"/> after a linear scan.
    /// </summary>
    public sealed class McapStreamingReadResult
    {
        /// <summary>Inventory and summary-like records discovered during the scan.</summary>
        public McapFileSummary Summary = new McapFileSummary();
        /// <summary>Messages matching the supplied read options.</summary>
        public List<McapMessage> Messages = new List<McapMessage>();
        /// <summary>Metadata body records discovered during the scan.</summary>
        public List<McapMetadata> Metadata = new List<McapMetadata>();
        /// <summary>Attachment body records discovered during the scan.</summary>
        public List<McapAttachment> Attachments = new List<McapAttachment>();
    }
}
