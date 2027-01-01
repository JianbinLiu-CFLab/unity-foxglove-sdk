// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Mcap/Remote
// Purpose: Local-only prototype endpoint model for remote MCAP manifest/data behavior.

using System;
using System.IO;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using Unity.FoxgloveSDK.Transport;

namespace Unity.FoxgloveSDK.IO
{
    /// <summary>Local-file prototype for Remote Data Loader style manifest and data operations.</summary>
    public sealed partial class RemoteMcapDataSourcePrototype
    {
        /// <summary>Default cap for data responses buffered fully in memory.</summary>
        public const long DefaultMaxInMemoryDataBytes = 16L * 1024L * 1024L;

        private readonly string _mcapPath;
        private readonly string _baseSourceId;
        private readonly string _manifestName;
        private readonly string _requiredBearerToken;
        private readonly byte[] _requiredBearerTokenBytes;
        private readonly string _dataRoute;
        private readonly string _directFileRoute;
        private readonly long _maxInMemoryDataBytes;
        private readonly Func<string> _generationVersionProvider;
        private readonly object _fileStampGate = new object();
        private readonly object _manifestCacheGate = new object();
        private FileStamp _observedStamp;
        private bool _hasObservedStamp;
        private int _fullContentHashComputations;
        private ManifestCacheEntry _cachedManifest;

        private struct FileStamp
        {
            public long Length;
            public string ContentHash;
            public string FileChangeToken;
            public string GenerationVersion;
        }

        private sealed class ManifestCacheEntry
        {
            private byte[] _cachedManifestBytes;
            public readonly FileStamp Stamp;
            public readonly RemoteMcapManifest Manifest;

            public ManifestCacheEntry(FileStamp stamp, RemoteMcapManifest manifest)
            {
                Stamp = stamp;
                Manifest = manifest;
            }

            public byte[] GetBytes()
            {
                lock (this)
                {
                    return _cachedManifestBytes ??=
                        Encoding.UTF8.GetBytes(RemoteMcapOfficialManifestSerializer.Serialize(Manifest));
                }
            }
        }

        private sealed class RecordingChangedException : IOException
        {
        }

        /// <summary>Creates a single-file Remote Data Loader prototype around one local MCAP path.</summary>
        public RemoteMcapDataSourcePrototype(
            string mcapPath,
            string sourceId,
            string manifestName,
            string requiredBearerToken,
            long maxInMemoryDataBytes = DefaultMaxInMemoryDataBytes,
            string dataRoute = null,
            string directFileRoute = null,
            Func<string> generationVersionProvider = null)
        {
            _mcapPath = mcapPath ?? throw new ArgumentNullException(nameof(mcapPath));
            _baseSourceId = string.IsNullOrEmpty(sourceId) ? "local-mcap" : sourceId;
            _manifestName = string.IsNullOrEmpty(manifestName) ? _baseSourceId : manifestName;
            _requiredBearerToken = requiredBearerToken ?? string.Empty;
            _requiredBearerTokenBytes = string.IsNullOrEmpty(_requiredBearerToken)
                ? Array.Empty<byte>()
                : Encoding.UTF8.GetBytes(_requiredBearerToken);
            _dataRoute = string.IsNullOrEmpty(dataRoute)
                ? "/data"
                : dataRoute;
            _directFileRoute = string.IsNullOrEmpty(directFileRoute)
                ? "/v1/files/" + Uri.EscapeDataString(_baseSourceId) + ".mcap"
                : directFileRoute;
            _maxInMemoryDataBytes = maxInMemoryDataBytes;
            _generationVersionProvider = generationVersionProvider;
        }

        /// <summary>Relative direct-file route accepted by Foxglove's stock Remote files dialog.</summary>
        public string DirectFileRoute => _directFileRoute;

        /// <summary>Returns manifest metadata for the configured MCAP file.</summary>
        public RemoteMcapManifestResponse GetManifest(RemoteMcapRequest request)
        {
            var entry = GetManifestEntry(request, out var authorization, out var error);
            return error ?? new RemoteMcapManifestResponse
            {
                Status = RemoteMcapResponseStatus.Ok,
                Authorization = authorization,
                Manifest = CloneManifest(entry.Manifest)
            };
        }

        internal byte[] GetManifestBytes(RemoteMcapRequest request, out RemoteMcapManifestResponse error)
            => GetManifestEntry(request, out _, out error)?.GetBytes() ?? Array.Empty<byte>();

        private ManifestCacheEntry GetManifestEntry(
            RemoteMcapRequest request,
            out RemoteMcapAuthorizationResult authorization,
            out RemoteMcapManifestResponse error)
        {
            request = request ?? new RemoteMcapRequest();
            authorization = Authorize(request);
            if (!authorization.Allowed)
            {
                error = ManifestProblem(RemoteMcapResponseStatus.Unauthorized, "Unauthorized",
                    "Manifest request is not authorized for this MCAP source.");
            }
            else if (IsUnsupportedMultiSource(request))
            {
                error = ManifestProblem(RemoteMcapResponseStatus.Unsupported, "UnsupportedMultiSource",
                    "Phase 119 prototype supports one local MCAP source only.");
            }
            else
            {
                try
                {
                    var entry = GetCachedManifestCore();
                    error = null;
                    return entry;
                }
                catch (Exception ex) when (IsSourceIoFailure(ex))
                {
                    var problem = DescribeSourceIoFailure(ex);
                    error = ManifestProblem(problem.Status, problem.Code, problem.Message);
                }
                catch (InvalidDataException)
                {
                    error = ManifestProblem(RemoteMcapResponseStatus.Error, "ManifestReadFailed",
                        "Requested MCAP manifest could not be read.");
                }
            }

            error.Authorization = authorization;
            return null;
        }

        /// <summary>Returns the complete MCAP file as bytes when it is within the configured memory cap.</summary>
        public RemoteMcapDataResponse GetData(RemoteMcapRequest request)
        {
            request = request ?? new RemoteMcapRequest();
            var authorization = Authorize(request);
            if (!authorization.Allowed)
            {
                var denied = DataProblem(RemoteMcapResponseStatus.Unauthorized, "Unauthorized",
                    "Data request is not authorized for this MCAP source.");
                denied.Authorization = authorization;
                return denied;
            }

            if (IsUnsupportedMultiSource(request))
                return DataProblem(RemoteMcapResponseStatus.Unsupported, "UnsupportedMultiSource",
                    "Phase 119 prototype supports one local MCAP source only.");

            try
            {
                using var input = OpenRecording();
                var sourceId = GetCurrentSourceId(ReadRecordingStamp(input));
                if (!string.Equals(request.SourceId, sourceId, StringComparison.Ordinal))
                    return DataProblem(RemoteMcapResponseStatus.NotFound, "SourceNotFound",
                        "Requested MCAP source id is not available in this prototype.");

                return new RemoteMcapDataResponse
                {
                    Status = RemoteMcapResponseStatus.Ok,
                    Authorization = authorization,
                    SourceId = sourceId,
                    Data = ReadAllBytesWithinCap(input, _maxInMemoryDataBytes)
                };
            }
            catch (RemoteMcapRangeTooLargeException)
            {
                return DataProblem(RemoteMcapResponseStatus.Unsupported, "DataTooLargeForInMemoryResponse",
                    "Requested MCAP data exceeds the prototype in-memory byte response cap; use GetDataStream.");
            }
            catch (Exception ex) when (IsSourceIoFailure(ex))
            {
                var problem = DescribeSourceIoFailure(ex);
                return DataProblem(problem.Status, problem.Code, problem.Message);
            }
        }

        /// <summary>Returns an owned MCAP stream for the requested inclusive log-time range.</summary>
        public RemoteMcapDataStreamResponse GetDataStream(RemoteMcapRequest request)
            => GetDataStream(request, CancellationToken.None);

        /// <summary>Returns an owned MCAP stream while observing request cancellation during range construction.</summary>
        internal RemoteMcapDataStreamResponse GetDataStream(
            RemoteMcapRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            request = request ?? new RemoteMcapRequest();
            var authorization = Authorize(request);
            if (!authorization.Allowed)
            {
                var denied = DataStreamProblem(RemoteMcapResponseStatus.Unauthorized, "Unauthorized",
                    "Data request is not authorized for this MCAP source.");
                denied.Authorization = authorization;
                return denied;
            }

            if (IsUnsupportedMultiSource(request))
                return DataStreamProblem(RemoteMcapResponseStatus.Unsupported, "UnsupportedMultiSource",
                    "Phase 119 prototype supports one local MCAP source only.");

            try
            {
                using var input = OpenRecording();
                var sourceId = GetCurrentSourceId(ReadRecordingStamp(input));
                if (!string.Equals(request.SourceId, sourceId, StringComparison.Ordinal))
                    return DataStreamProblem(RemoteMcapResponseStatus.NotFound, "SourceNotFound",
                        "Requested MCAP source id is not available in this prototype.");

                var slice = RemoteMcapRangeWriter.CreateSlice(
                    input,
                    request,
                    _maxInMemoryDataBytes,
                    cancellationToken);
                return new RemoteMcapDataStreamResponse
                {
                    Status = RemoteMcapResponseStatus.Ok,
                    Authorization = authorization,
                    SourceId = sourceId,
                    Length = slice.Length,
                    DataStream = slice
                };
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (RemoteMcapRangeTooLargeException ex)
            {
                return DataStreamProblem(RemoteMcapResponseStatus.Unsupported, "DataTooLargeForInMemoryResponse",
                    ex.Message);
            }
            catch (Exception ex) when (IsSourceIoFailure(ex))
            {
                var problem = DescribeSourceIoFailure(ex);
                return DataStreamProblem(problem.Status, problem.Code, problem.Message);
            }
            catch (Exception)
            {
                return DataStreamProblem(RemoteMcapResponseStatus.Error, "RangeSliceFailed",
                    "Requested MCAP range could not be re-emitted.");
            }
        }

        /// <summary>Opens the configured MCAP file for direct byte-range HTTP reads.</summary>
        public RemoteMcapDataStreamResponse GetDirectFileStream(RemoteMcapRequest request)
        {
            request = request ?? new RemoteMcapRequest();
            var authorization = Authorize(request);
            if (!authorization.Allowed)
            {
                var denied = DataStreamProblem(RemoteMcapResponseStatus.Unauthorized, "Unauthorized",
                    "Direct file request is not authorized for this MCAP source.");
                denied.Authorization = authorization;
                return denied;
            }

            if (IsUnsupportedMultiSource(request))
                return DataStreamProblem(RemoteMcapResponseStatus.Unsupported, "UnsupportedMultiSource",
                    "Phase 119 prototype supports one local MCAP source only.");

            FileStream input = null;
            try
            {
                input = OpenRecording();
                var sourceId = GetCurrentSourceId(ReadRecordingStamp(input));
                if (!string.IsNullOrEmpty(request.SourceId)
                    && !string.Equals(request.SourceId, sourceId, StringComparison.Ordinal))
                    return DataStreamProblem(RemoteMcapResponseStatus.NotFound, "SourceNotFound",
                        "Requested MCAP source id is not available in this prototype.");

                var response = new RemoteMcapDataStreamResponse
                {
                    Status = RemoteMcapResponseStatus.Ok,
                    Authorization = authorization,
                    SourceId = sourceId,
                    Length = input.Length,
                    DataStream = input
                };
                input = null;
                return response;
            }
            catch (Exception ex) when (IsSourceIoFailure(ex))
            {
                var problem = DescribeSourceIoFailure(ex);
                return DataStreamProblem(problem.Status, problem.Code, problem.Message);
            }
            finally
            {
                input?.Dispose();
            }
        }

        internal bool HasRequiredBearerToken => !string.IsNullOrEmpty(_requiredBearerToken);

        private RemoteMcapAuthorizationResult Authorize(RemoteMcapRequest request)
        {
            if (string.IsNullOrEmpty(_requiredBearerToken))
                return RemoteMcapAuthorizationResult.Allow();

            var token = request.BearerToken ?? string.Empty;
            const string bearerPrefix = "Bearer ";
            if (token.StartsWith(bearerPrefix, StringComparison.OrdinalIgnoreCase))
                token = token.Substring(bearerPrefix.Length);

            return ManagedWebSocketOptions.FixedTimeEqualsUtf8(_requiredBearerTokenBytes, token)
                ? RemoteMcapAuthorizationResult.Allow()
                : RemoteMcapAuthorizationResult.Deny("Bearer token rejected.");
        }

        private ManifestCacheEntry GetCachedManifestCore()
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    using var input = OpenRecording();
                    var stamp = ReadRecordingStamp(input);
                    lock (_manifestCacheGate)
                    {
                        if (_cachedManifest != null && SameStamp(_cachedManifest.Stamp, stamp))
                            return _cachedManifest;
                    }

                    using var loader = new McapDataLoader(input, leaveOpen: true);
                    var sourceId = GetCurrentSourceId(stamp);
                    var manifest = RemoteMcapManifestMapper.FromInitialization(
                        loader.Initialize(),
                        _manifestName,
                        sourceId,
                        BuildDataRoute(sourceId));
                    if (!IsCurrentRecording(stamp))
                        continue;

                    lock (_manifestCacheGate)
                    {
                        if (_cachedManifest == null || !SameStamp(_cachedManifest.Stamp, stamp))
                            _cachedManifest = new ManifestCacheEntry(stamp, manifest);
                        return _cachedManifest;
                    }
                }
                catch (RecordingChangedException)
                {
                }
            }

            throw new RecordingChangedException();
        }

        private string GetCurrentSourceId(FileStamp stamp)
            => _baseSourceId + "@" + (stamp.GenerationVersion == null
                ? stamp.ContentHash
                : "generation:" + stamp.GenerationVersion);

        private string BuildDataRoute(string sourceId)
        {
            var effectiveSourceId = Uri.EscapeDataString(sourceId ?? _baseSourceId);
            var queryStart = _dataRoute.IndexOf('?');
            if (queryStart < 0)
                return _dataRoute + "?sourceId=" + effectiveSourceId;

            var path = _dataRoute.Substring(0, queryStart);
            var query = _dataRoute.Substring(queryStart + 1);
            var parts = query.Split('&');
            var replaced = false;
            for (var i = 0; i < parts.Length; i++)
            {
                var equals = parts[i].IndexOf('=');
                var key = equals >= 0 ? parts[i].Substring(0, equals) : parts[i];
                if (!string.Equals(key, "recordingId", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(key, "sourceId", StringComparison.OrdinalIgnoreCase))
                    continue;

                parts[i] = key + "=" + effectiveSourceId;
                replaced = true;
            }

            if (!replaced)
                query = query.Length == 0
                    ? "sourceId=" + effectiveSourceId
                    : query + "&sourceId=" + effectiveSourceId;
            else
                query = string.Join("&", parts);

            return path + "?" + query;
        }

        private FileStream OpenRecording()
            => new FileStream(_mcapPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);

        private FileStamp ReadRecordingStamp(FileStream input)
        {
            if (_generationVersionProvider == null)
                return ReadFileStamp(input, requireContentHash: true);

            var stamp = ReadFileStamp(input, requireContentHash: false);
            var generationVersion = _generationVersionProvider();
            if (string.IsNullOrEmpty(generationVersion))
                return ReadFileStamp(input, requireContentHash: true);

            stamp.GenerationVersion = generationVersion;
            if (!IsCurrentRecording(stamp))
                throw new RecordingChangedException();
            return stamp;
        }

        private bool IsCurrentRecording(FileStamp stamp)
        {
            try
            {
                using var input = OpenRecording();
                return SameRecording(stamp, ReadFileStamp(input, requireContentHash: stamp.GenerationVersion == null));
            }
            catch (IOException ex) when (ex is FileNotFoundException || ex is DirectoryNotFoundException)
            {
                return false;
            }
        }

        private FileStamp ReadFileStamp(FileStream input, bool requireContentHash)
        {
            lock (_fileStampGate)
            {
                var length = input.Length;
                var hasFileChangeToken = RecordingFileStamp.TryGetFileChangeToken(
                    input.SafeFileHandle, requireContentHash, out var fileChangeToken);
                if (!requireContentHash && hasFileChangeToken)
                    return new FileStamp { Length = length, FileChangeToken = fileChangeToken };

                if (hasFileChangeToken
                    && _hasObservedStamp
                    && _observedStamp.Length == length
                    && string.Equals(
                        _observedStamp.FileChangeToken,
                        fileChangeToken,
                        StringComparison.Ordinal))
                {
                    return _observedStamp;
                }

                Interlocked.Increment(ref _fullContentHashComputations);
                using var sha = SHA256.Create();
                input.Position = 0;
                var hash = sha.ComputeHash(input);
                input.Position = 0;
                if (length != input.Length)
                    throw new RecordingChangedException();

                var stamp = new FileStamp
                {
                    Length = length,
                    ContentHash = ToHex(hash),
                    FileChangeToken = hasFileChangeToken ? fileChangeToken : string.Empty
                };
                _observedStamp = stamp;
                _hasObservedStamp = hasFileChangeToken;
                return stamp;
            }
        }

        internal static bool TryParseWindowsUsnRecord(IntPtr record, uint bytesReturned, out long usn)
            => RecordingFileStamp.TryParseWindowsUsnRecord(record, bytesReturned, out usn);

        internal static bool TryGetWindowsUsnOffset(short majorVersion, uint bytesReturned, out int usnOffset)
            => RecordingFileStamp.TryGetWindowsUsnOffset(majorVersion, bytesReturned, out usnOffset);

        internal static bool TryParseWindowsUsnRecord(ReadOnlySpan<byte> record, out long usn)
            => RecordingFileStamp.TryParseWindowsUsnRecord(record, out usn);
    }
}
