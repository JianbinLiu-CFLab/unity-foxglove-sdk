// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Manager
// Purpose: Serializable asset root mapping used by FoxgloveManager.

using UnityEngine;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>
    /// Defines an asset root mapping for fetchAsset requests.
    /// </summary>
    [System.Serializable]
    public struct AssetRootDefinition
    {
        /// <summary>
        /// Default maximum fetchable asset size in megabytes.
        /// </summary>
        private const double DefaultMaxMegabytes = 16d;

        /// <summary>
        /// Converts megabytes to kilobytes.
        /// </summary>
        private const double KilobytesPerMegabyte = 1024d;

        /// <summary>
        /// Converts kilobytes to bytes.
        /// </summary>
        private const double BytesPerKilobyte = 1024d;

        /// <summary>
        /// URI prefix associated with this asset root.
        /// </summary>
        [Tooltip("URI prefix, e.g. asset://demo/")]
        public string uriPrefix;

        /// <summary>
        /// Local folder path, relative to the project root or absolute.
        /// </summary>
        [Tooltip("Local folder path (relative to project root or absolute)")]
        public string localRoot;

        /// <summary>
        /// Maximum fetchable file size in megabytes.
        /// </summary>
        [Tooltip("Maximum file size in MB (16 MB recommended)")]
        public float maxMB;

        /// <summary>
        /// Maximum fetchable file size in bytes.
        /// </summary>
        public long MaxBytesOrDefault
        {
            get
            {
                var megabytes = maxMB > 0 ? maxMB : DefaultMaxMegabytes;
                var bytes = megabytes * KilobytesPerMegabyte * BytesPerKilobyte;
                if (bytes >= long.MaxValue)
                    return long.MaxValue;

                return bytes <= 0 ? 0 : (long)bytes;
            }
        }
    }
}
