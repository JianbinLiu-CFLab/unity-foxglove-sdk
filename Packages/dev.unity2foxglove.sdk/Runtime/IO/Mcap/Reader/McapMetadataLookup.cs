// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Mcap
// Purpose: Shared bounded metadata lookup across summary indexes and data-section fallback scans.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Unity.FoxgloveSDK.IO
{
    /// <summary>
    /// Resolves MCAP metadata records using summary metadata indexes when complete,
    /// falling back to a bounded data-section scan with cached index-validation state.
    /// </summary>
    internal sealed class McapMetadataLookup
    {
        private readonly McapReader _reader;
        private readonly McapFileSummary _summary;
        private readonly bool _cacheIndexValidation;
        private List<McapReader.McapMetadataRecordIndex> _fallbackCache;
        private bool _fallbackScanComplete;
        private bool _indexValidationComputed;
        private bool _indexIsComplete;

        internal McapMetadataLookup(
            McapReader reader,
            McapFileSummary summary,
            bool cacheIndexValidation = true)
        {
            _reader = reader ?? throw new ArgumentNullException(nameof(reader));
            _summary = summary ?? throw new ArgumentNullException(nameof(summary));
            _cacheIndexValidation = cacheIndexValidation;
        }

        /// <summary>
        /// Finds the first metadata record matching <paramref name="name"/>.
        /// </summary>
        internal McapMetadata FindMetadata(string name)
        {
            return string.IsNullOrEmpty(name)
                ? null
                : FindMetadata(candidate => string.Equals(candidate, name, StringComparison.Ordinal), _ => true);
        }

        /// <summary>
        /// Reads the first metadata record whose name and content match, with or without a metadata index.
        /// </summary>
        internal McapMetadata FindMetadata(Func<string, bool> nameMatches, Func<McapMetadata, bool> contentMatches)
        {
            var hasWrongIndex = false;
            foreach (var index in _summary.MetadataIndexes ?? Enumerable.Empty<McapMetadataIndex>())
            {
                if (index == null || !nameMatches(index.Name))
                    continue;

                var metadata = _reader.ReadMetadataAt(index.Offset);
                if (metadata == null || !nameMatches(metadata.Name))
                    hasWrongIndex = true;
                else if (contentMatches(metadata))
                    return metadata;
            }

            if (!hasWrongIndex && HasCompleteMetadataIndex())
                return null;

            if (!_fallbackScanComplete)
            {
                _fallbackCache = _reader.BuildMetadataIndexInDataSection(_summary.DataSectionEndOffset);
                _fallbackScanComplete = true;
            }

            for (var i = 0; i < _fallbackCache.Count; i++)
            {
                var fallback = _fallbackCache[i];
                if (!nameMatches(fallback.Name))
                    continue;

                var metadata = _reader.ReadMetadataAt(fallback.Offset);
                if (metadata != null && contentMatches(metadata))
                    return metadata;
            }

            return null;
        }

        private bool HasCompleteMetadataIndex()
        {
            if (_cacheIndexValidation && _indexValidationComputed)
                return _indexIsComplete;

            var metadataCount = _summary.Statistics?.MetadataCount;
            var indexes = _summary.MetadataIndexes;
            if (!metadataCount.HasValue
                || (ulong)(indexes?.Count ?? 0) != metadataCount.Value)
                return CacheIndexValidation(false);
            if (indexes == null || indexes.Count == 0)
                return CacheIndexValidation(true);

            var offsets = new HashSet<ulong>();
            try
            {
                for (var i = 0; i < indexes.Count; i++)
                {
                    var index = indexes[i];
                    if (index == null
                        || !offsets.Add(index.Offset))
                        return CacheIndexValidation(false);
                    var metadata = _reader.ReadMetadataAt(index.Offset);
                    if (metadata == null
                        || !string.Equals(metadata.Name, index.Name, StringComparison.Ordinal))
                        return CacheIndexValidation(false);
                }
            }
            catch (Exception)
            {
                return CacheIndexValidation(false);
            }

            return CacheIndexValidation(true);
        }

        private bool CacheIndexValidation(bool isComplete)
        {
            if (_cacheIndexValidation)
            {
                _indexIsComplete = isComplete;
                _indexValidationComputed = true;
            }
            return isComplete;
        }
    }
}
