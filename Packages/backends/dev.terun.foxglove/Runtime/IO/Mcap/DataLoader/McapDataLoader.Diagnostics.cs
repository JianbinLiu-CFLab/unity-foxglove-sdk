// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Mcap/DataLoader
// Purpose: Diagnostic problem construction for MCAP DataLoader initialization.

using System;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;

namespace Unity.FoxgloveSDK.IO
{
    public sealed partial class McapDataLoader
    {
        private void AddSequentialFallbackProblems(McapDataLoaderInitialization initialization)
        {
            var chunkIndexes = _reader.Summary?.ChunkIndexes;
            if (chunkIndexes != null && chunkIndexes.Count > 0)
                return;

            initialization.Problems.Add(new McapDataLoaderProblem(
                McapDataLoaderProblemSeverity.Warning,
                "MCAP file has no chunk indexes; queries will use bounded sequential fallback.",
                "UnindexedSequentialFallback",
                "Large unindexed files may require adding MCAP chunk indexes or increasing explicit fallback limits."));

            if (_sourceLengthBytes >= 0 &&
                _sequentialReadLimits.MaxPayloadBytes > 0 &&
                _sourceLengthBytes > _sequentialReadLimits.MaxPayloadBytes)
            {
                initialization.Problems.Add(new McapDataLoaderProblem(
                    McapDataLoaderProblemSeverity.Warning,
                    "MCAP file size exceeds the sequential fallback payload limit.",
                    "UnindexedFileExceedsSequentialPayloadLimit",
                    "Queries may fail with MaxPayloadBytes unless the file is indexed or the limit is explicitly raised."));
            }

            var messageCount = _reader.Summary?.Statistics?.MessageCount ?? 0UL;
            if (_sequentialReadLimits.MaxMessages > 0 &&
                messageCount > (ulong)_sequentialReadLimits.MaxMessages)
            {
                initialization.Problems.Add(new McapDataLoaderProblem(
                    McapDataLoaderProblemSeverity.Warning,
                    "MCAP message count exceeds the sequential fallback message limit.",
                    "UnindexedFileExceedsSequentialMessageLimit",
                    "Queries may fail with MaxMessages unless the file is indexed or the limit is explicitly raised."));
            }
        }

        private void AddSchemaReferenceProblems(McapDataLoaderInitialization initialization)
        {
            for (var i = 0; i < initialization.Channels.Count; i++)
            {
                var channel = initialization.Channels[i];
                if (channel.SchemaId != 0 && !_schemaMap.ContainsKey(channel.SchemaId))
                {
                    initialization.Problems.Add(new McapDataLoaderProblem(
                        McapDataLoaderProblemSeverity.Warning,
                        "MCAP channel references a schema ID that is not present in the summary.",
                        "UnknownSchemaId",
                        "The raw message payload is still available; typed decoding may not be possible."));
                }
            }
        }

        private void AddTerunSchemaMetadataProblems(McapDataLoaderInitialization initialization)
        {
            var metadata = _reader.FindMetadata(TerunSchemaMcapMetadata.MetadataName);
            if (metadata == null
                && _reader.FindMetadata(
                    TerunSchemaMcapMetadata.IsSchemaRecordNameOfAnotherSdkVersion,
                    TerunSchemaMcapMetadata.ContainsSchemaIdentity) != null)
            {
                initialization.Problems.Add(ToProblem(TerunSchemaMcapMetadata.CreateOtherSdkVersionResult(
                    null, TerunSchemaInfoRegistry.Current, SchemaIdentityMode.Warn)));
                return;
            }

            if (metadata == null)
            {
                initialization.Problems.Add(new McapDataLoaderProblem(
                    McapDataLoaderProblemSeverity.Warning,
                    "Recorded MCAP does not contain Terun schema metadata; local raw loading will continue.",
                    "TerunSchemaMetadataMissing"));
                return;
            }

            if (metadata?.Metadata == null || !metadata.Metadata.TryGetValue("value", out var value))
            {
                initialization.Problems.Add(new McapDataLoaderProblem(
                    McapDataLoaderProblemSeverity.Warning,
                    "Recorded Terun schema metadata is missing its value entry; local raw loading will continue.",
                    "TerunSchemaMetadataMalformed"));
                return;
            }

            var result = TerunSchemaMcapMetadata.EvaluateRecordedJson(value, TerunSchemaInfoRegistry.Current);
            initialization.Problems.Add(ToProblem(result));
        }

        private static McapDataLoaderProblem ToProblem(TerunReplaySchemaGuardResult result)
        {
            if (result == null)
                return new McapDataLoaderProblem(
                    McapDataLoaderProblemSeverity.Warning,
                    "Recorded MCAP does not contain usable Terun schema metadata; local raw loading will continue.",
                    "TerunSchemaMetadataMissing");

            switch (result.State)
            {
                case TerunReplaySchemaGuardState.Match:
                    return new McapDataLoaderProblem(
                        McapDataLoaderProblemSeverity.Info,
                        "Recorded Terun schema metadata matches the current runtime manifest hash.",
                        "TerunSchemaMetadataMatch");
                case TerunReplaySchemaGuardState.MissingRecorded:
                    return new McapDataLoaderProblem(
                        McapDataLoaderProblemSeverity.Warning,
                        "Recorded MCAP does not contain Terun schema metadata; local raw loading will continue.",
                        "TerunSchemaMetadataMissing");
                case TerunReplaySchemaGuardState.MissingCurrent:
                    return new McapDataLoaderProblem(
                        McapDataLoaderProblemSeverity.Warning,
                        "Current runtime does not expose generated Terun schema info; local raw loading will continue.",
                        "TerunSchemaMetadataMissingCurrent");
                case TerunReplaySchemaGuardState.MalformedRecorded:
                    return new McapDataLoaderProblem(
                        McapDataLoaderProblemSeverity.Warning,
                        "Recorded Terun schema metadata is malformed; local raw loading will continue.",
                        "TerunSchemaMetadataMalformed");
                case TerunReplaySchemaGuardState.Mismatch:
                    return new McapDataLoaderProblem(
                        McapDataLoaderProblemSeverity.Error,
                        "Recorded Terun schema metadata does not match the current runtime manifest; local raw loading will continue.",
                        "TerunSchemaMetadataMismatch",
                        "Replay may still be blocked by Phase 114 strict schema identity policy.");
                default:
                    return new McapDataLoaderProblem(
                        McapDataLoaderProblemSeverity.Warning,
                        result.Message ?? string.Empty,
                        "TerunSchemaMetadataUnknown");
            }
        }
    }
}
