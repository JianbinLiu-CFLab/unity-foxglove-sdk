// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Mcap/Remote
// Purpose: Platform file-change token, Windows USN record parsing, and native handle P/Invokes.

using System;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Unity.FoxgloveSDK.IO
{
    internal static class RecordingFileStamp
    {
        internal static bool TryGetFileChangeToken(SafeFileHandle handle, bool requireJournal, out string token)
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
    }
}
