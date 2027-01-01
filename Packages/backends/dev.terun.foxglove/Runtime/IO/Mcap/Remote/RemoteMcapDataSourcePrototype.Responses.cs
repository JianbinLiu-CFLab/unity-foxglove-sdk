// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Mcap/Remote
// Purpose: Stamp equality, bounded reads, error responses, and manifest cloning for RemoteMcapDataSourcePrototype.

using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Unity.FoxgloveSDK.IO
{
    public sealed partial class RemoteMcapDataSourcePrototype
    {
        private static bool SameStamp(FileStamp left, FileStamp right)
            => string.Equals(left.GenerationVersion, right.GenerationVersion, StringComparison.Ordinal)
               && SameRecording(left, right);

        private static bool SameRecording(FileStamp left, FileStamp right)
            => left.Length == right.Length
               && string.Equals(left.FileChangeToken, right.FileChangeToken, StringComparison.Ordinal)
               && string.Equals(left.ContentHash, right.ContentHash, StringComparison.Ordinal);

        private static string ToHex(byte[] bytes)
        {
            var builder = new StringBuilder(bytes.Length * 2);
            foreach (var value in bytes)
                builder.Append(value.ToString("x2", CultureInfo.InvariantCulture));
            return builder.ToString();
        }

        private static byte[] ReadAllBytesWithinCap(FileStream input, long maxBytes)
        {
            if (maxBytes >= 0 && input.Length > maxBytes)
                throw new RemoteMcapRangeTooLargeException("Requested MCAP file exceeds the in-memory byte response cap.");

            using var output = maxBytes >= 0 ? new BoundedMemoryStream(maxBytes) : new MemoryStream();
            input.CopyTo(output);
            return output.ToArray();
        }

        private static bool IsSourceIoFailure(Exception exception)
            => exception is IOException || exception is UnauthorizedAccessException;

        private static (RemoteMcapResponseStatus Status, string Code, string Message) DescribeSourceIoFailure(Exception exception)
        {
            if (exception is FileNotFoundException || exception is DirectoryNotFoundException)
                return (RemoteMcapResponseStatus.NotFound, "SourceFileNotFound",
                    "Requested MCAP source file is not available on disk.");

            return (RemoteMcapResponseStatus.Unavailable, "SourceFileUnavailable",
                "Requested MCAP source file is temporarily unavailable.");
        }

        private static bool IsUnsupportedMultiSource(RemoteMcapRequest request)
        {
            return request.RequestMultipleSources
                || (request.RequestedSourceIds != null && request.RequestedSourceIds.Count > 1);
        }

        private static RemoteMcapManifestResponse ManifestProblem(
            RemoteMcapResponseStatus status,
            string code,
            string message)
        {
            var response = new RemoteMcapManifestResponse { Status = status };
            response.Problems.Add(new RemoteMcapProblem(ToProblemSeverity(status), code, message));
            return response;
        }

        private static RemoteMcapDataResponse DataProblem(
            RemoteMcapResponseStatus status,
            string code,
            string message)
        {
            var response = new RemoteMcapDataResponse { Status = status };
            response.Problems.Add(new RemoteMcapProblem(ToProblemSeverity(status), code, message));
            return response;
        }

        private static RemoteMcapDataStreamResponse DataStreamProblem(
            RemoteMcapResponseStatus status,
            string code,
            string message)
        {
            var response = new RemoteMcapDataStreamResponse { Status = status };
            response.Problems.Add(new RemoteMcapProblem(ToProblemSeverity(status), code, message));
            return response;
        }

        private static RemoteMcapProblemSeverity ToProblemSeverity(RemoteMcapResponseStatus status)
        {
            return status == RemoteMcapResponseStatus.Ok
                ? RemoteMcapProblemSeverity.Info
                : status == RemoteMcapResponseStatus.Unsupported
                    ? RemoteMcapProblemSeverity.Warning
                    : RemoteMcapProblemSeverity.Error;
        }

        private static RemoteMcapManifest CloneManifest(RemoteMcapManifest source)
        {
            var clone = new RemoteMcapManifest { Name = source?.Name ?? string.Empty };
            if (source?.Sources == null)
                return clone;

            for (var i = 0; i < source.Sources.Count; i++)
                clone.Sources.Add(CloneSource(source.Sources[i]));
            return clone;
        }

        private static RemoteMcapSource CloneSource(RemoteMcapSource source)
        {
            var clone = new RemoteMcapSource
            {
                Id = source?.Id ?? string.Empty,
                Name = source?.Name ?? string.Empty,
                DataUrl = source?.DataUrl ?? string.Empty,
                HasTimeRange = source?.HasTimeRange ?? false,
                StartTimeNs = source?.StartTimeNs ?? 0UL,
                EndTimeNs = source?.EndTimeNs ?? 0UL
            };

            if (source?.Topics != null)
                for (var i = 0; i < source.Topics.Count; i++)
                    clone.Topics.Add(CloneTopic(source.Topics[i]));
            if (source?.Schemas != null)
                for (var i = 0; i < source.Schemas.Count; i++)
                    clone.Schemas.Add(CloneSchema(source.Schemas[i]));
            if (source?.Problems != null)
                for (var i = 0; i < source.Problems.Count; i++)
                    clone.Problems.Add(CloneProblem(source.Problems[i]));
            return clone;
        }

        private static RemoteMcapTopic CloneTopic(RemoteMcapTopic topic)
        {
            return new RemoteMcapTopic
            {
                ChannelId = topic?.ChannelId ?? 0,
                Name = topic?.Name ?? string.Empty,
                MessageEncoding = topic?.MessageEncoding ?? string.Empty,
                SchemaId = topic?.SchemaId ?? 0
            };
        }

        private static RemoteMcapSchema CloneSchema(RemoteMcapSchema schema)
        {
            return new RemoteMcapSchema
            {
                Id = schema?.Id ?? 0,
                Name = schema?.Name ?? string.Empty,
                Encoding = schema?.Encoding ?? string.Empty,
                DataBase64 = schema?.DataBase64 ?? string.Empty,
                DataLength = schema?.DataLength ?? 0
            };
        }

        private static RemoteMcapProblem CloneProblem(RemoteMcapProblem problem)
        {
            return new RemoteMcapProblem(
                problem?.Severity ?? RemoteMcapProblemSeverity.Info,
                problem?.Code ?? string.Empty,
                problem?.Message ?? string.Empty,
                problem?.Tip ?? string.Empty);
        }
    }
}
