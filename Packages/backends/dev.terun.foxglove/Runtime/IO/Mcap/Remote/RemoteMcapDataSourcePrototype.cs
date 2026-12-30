// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Mcap/Remote
// Purpose: Local-only prototype endpoint model for remote MCAP manifest/data behavior.

using System;
using System.IO;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using Unity.FoxgloveSDK.Transport;

namespace Unity.FoxgloveSDK.IO
{
    /// <summary>Local-file prototype for Remote Data Loader style manifest and data operations.</summary>
    public sealed class RemoteMcapDataSourcePrototype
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
                var hasFileChangeToken = TryGetFileChangeToken(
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

        private static bool TryGetFileChangeToken(SafeFileHandle handle, bool requireJournal, out string token)
        {
            token = string.Empty;
            if (handle == null || handle.IsInvalid)
                return false;

            try
            {
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                {
                    var usn = 0L;
                    if (!GetFileInformationByHandle(handle, out var information)
                        || !GetFileInformationByHandleEx(
                            handle,
                            FileBasicInfoClass,
                            out var basicInfo,
                            (uint)Marshal.SizeOf(typeof(FileBasicInfo)))
                        || (requireJournal && !TryGetWindowsUsn(handle, out usn)))
                        return false;

                    var fileIndex = ((ulong)information.FileIndexHigh << 32) | information.FileIndexLow;
                    token = string.Format(
                        CultureInfo.InvariantCulture,
                        "windows:{0:x8}:{1:x16}:{2}:{3}",
                        information.VolumeSerialNumber,
                        fileIndex,
                        basicInfo.ChangeTime,
                        usn);
                    return true;
                }

                if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                {
                    var descriptor = checked((int)handle.DangerousGetHandle().ToInt64());
                    var buffer = Marshal.AllocHGlobal(256);
                    try
                    {
                        if (Statx(descriptor, string.Empty, AtEmptyPath, StatxIno | StatxCtime | StatxMtime, buffer) != 0)
                            return false;

                        var inode = unchecked((ulong)Marshal.ReadInt64(buffer, StatxInodeOffset));
                        var changeSeconds = Marshal.ReadInt64(buffer, StatxCtimeSecondsOffset);
                        var changeNanoseconds = unchecked((uint)Marshal.ReadInt32(buffer, StatxCtimeNanosecondsOffset));
                        var modifiedSeconds = Marshal.ReadInt64(buffer, StatxMtimeSecondsOffset);
                        var modifiedNanoseconds = unchecked((uint)Marshal.ReadInt32(buffer, StatxMtimeNanosecondsOffset));
                        token = string.Format(
                            CultureInfo.InvariantCulture,
                            "linux:{0:x16}:{1}:{2}:{3}:{4}",
                            inode,
                            changeSeconds,
                            changeNanoseconds,
                            modifiedSeconds,
                            modifiedNanoseconds);
                        return true;
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(buffer);
                    }
                }
            }
            catch (Exception ex) when (
                ex is DllNotFoundException
                || ex is EntryPointNotFoundException
                || ex is BadImageFormatException
                || ex is OverflowException)
            {
                return false;
            }

            return false;
        }

        private static bool TryGetWindowsUsn(SafeFileHandle handle, out long usn)
        {
            usn = 0;
            var request = Marshal.AllocHGlobal(4);
            var output = Marshal.AllocHGlobal(1024);
            try
            {
                Marshal.WriteInt16(request, 0, 2);
                Marshal.WriteInt16(request, 2, 3);
                if (!DeviceIoControl(
                    handle,
                    FsctlReadFileUsnData,
                    request,
                    4,
                    output,
                    1024,
                    out var bytesReturned,
                    IntPtr.Zero)
                    || bytesReturned < 6)
                    return false;

                return TryParseWindowsUsnRecord(output, bytesReturned, out usn);
            }
            finally
            {
                Marshal.FreeHGlobal(request);
                Marshal.FreeHGlobal(output);
            }
        }

        internal static bool TryParseWindowsUsnRecord(
            IntPtr record,
            uint bytesReturned,
            out long usn)
        {
            usn = 0;
            if (record == IntPtr.Zero || bytesReturned < 6)
                return false;

            var majorVersion = Marshal.ReadInt16(record, 4);
            if (!TryGetWindowsUsnOffset(majorVersion, bytesReturned, out var usnOffset))
                return false;

            usn = Marshal.ReadInt64(record, usnOffset);
            return usn != 0;
        }

        internal static bool TryGetWindowsUsnOffset(
            short majorVersion,
            uint bytesReturned,
            out int usnOffset)
        {
            usnOffset = majorVersion switch
            {
                2 => 24,
                3 => 40,
                _ => 0
            };
            return usnOffset > 0
                && bytesReturned >= (uint)(usnOffset + sizeof(long));
        }

        internal static bool TryParseWindowsUsnRecord(
            ReadOnlySpan<byte> record,
            out long usn)
        {
            usn = 0;
            if (record.Length < 6)
                return false;

            var majorVersion = (short)(record[4] | (record[5] << 8));
            if (!TryGetWindowsUsnOffset(
                    majorVersion,
                    (uint)record.Length,
                    out var usnOffset))
                return false;

            ulong value = 0;
            for (var index = 0; index < sizeof(long); index++)
                value |= (ulong)record[usnOffset + index] << (index * 8);
            usn = unchecked((long)value);
            return usn != 0;
        }

        private const uint FsctlReadFileUsnData = 0x000900EB;
        private const int FileBasicInfoClass = 0;
        private const int AtEmptyPath = 0x1000;
        private const uint StatxIno = 0x0100;
        private const uint StatxCtime = 0x0800;
        private const uint StatxMtime = 0x0040;
        private const int StatxInodeOffset = 32;
        private const int StatxCtimeSecondsOffset = 96;
        private const int StatxCtimeNanosecondsOffset = 104;
        private const int StatxMtimeSecondsOffset = 112;
        private const int StatxMtimeNanosecondsOffset = 120;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeFileTime
        {
            internal uint Low;
            internal uint High;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ByHandleFileInformation
        {
            internal uint FileAttributes;
            internal NativeFileTime CreationTime;
            internal NativeFileTime LastAccessTime;
            internal NativeFileTime LastWriteTime;
            internal uint VolumeSerialNumber;
            internal uint FileSizeHigh;
            internal uint FileSizeLow;
            internal uint NumberOfLinks;
            internal uint FileIndexHigh;
            internal uint FileIndexLow;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FileBasicInfo
        {
            internal long CreationTime;
            internal long LastAccessTime;
            internal long LastWriteTime;
            internal long ChangeTime;
            internal uint FileAttributes;
            internal uint Reserved;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandle(
            SafeFileHandle file,
            out ByHandleFileInformation information);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeviceIoControl(
            SafeFileHandle device,
            uint controlCode,
            IntPtr inputBuffer,
            uint inputBufferSize,
            IntPtr outputBuffer,
            uint outputBufferSize,
            out uint bytesReturned,
            IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandleEx(
            SafeFileHandle file,
            int fileInformationClass,
            out FileBasicInfo fileInformation,
            uint bufferSize);

        [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
        private static extern int Statx(
            int directoryFileDescriptor,
            string path,
            int flags,
            uint mask,
            IntPtr buffer);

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
