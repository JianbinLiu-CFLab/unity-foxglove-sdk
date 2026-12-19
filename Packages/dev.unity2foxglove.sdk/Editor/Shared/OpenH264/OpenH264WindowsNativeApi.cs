// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Shared/OpenH264
// Purpose: Windows native handle opening primitives for the OpenH264 safe-file layer.

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Unity.FoxgloveSDK.Editor
{
    /// <summary>Opens verified Windows handles for OpenH264 file transactions.</summary>
    internal static partial class OpenH264WindowsNativeApi
    {
        /// <summary>Opens an existing local install root without following its final reparse point.</summary>
        internal static bool TryOpenRoot(
            string path,
            out SafeFileHandle handle,
            out OpenH264WindowsFileIdentity identity,
            out string reason)
        {
            handle = null;
            identity = default;
            reason = "";
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                reason = "Windows safe-file operations are unsupported on this platform.";
                return false;
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(path);
            }
            catch (Exception ex)
            {
                reason = "The install root is invalid: " + ex.Message;
                return false;
            }

            if (IsNetworkOrDevicePath(fullPath))
            {
                reason = "Secure OpenH264 transactions are unsupported for network roots.";
                return false;
            }

            if (!TryOpen(
                    ToNtPath(fullPath),
                    IntPtr.Zero,
                    GenericRead | Delete | Synchronize | FileListDirectory | FileAddFile | FileAddSubdirectory,
                    FileDirectoryFile | FileOpenReparsePoint | FileOpenForBackupIntent | FileSynchronousIoNonAlert,
                    FileOpen,
                    ShareRead,
                    out handle,
                    out reason))
                return false;

            if (!TryGetIdentity(handle, out identity, out reason))
            {
                handle.Dispose();
                handle = null;
                return false;
            }

            if (identity.IsReparsePoint)
            {
                handle.Dispose();
                handle = null;
                reason = "The install root is a reparse point.";
                return false;
            }

            if (!TryGetFinalPath(handle, out var actualPath)
                || !PathsEqual(fullPath, actualPath))
            {
                handle.Dispose();
                handle = null;
                reason = "The install root resolves through a different path.";
                return false;
            }

            return true;
        }

        /// <summary>Creates a directory that only its owner and SYSTEM can access and keeps it locked against replacement.</summary>
        internal static bool TryCreatePrivateDirectory(
            string path,
            out SafeFileHandle handle,
            out OpenH264WindowsFileIdentity identity,
            out string finalPath,
            out string reason)
        {
            handle = null;
            identity = default;
            finalPath = "";
            var fullPath = Path.GetFullPath(path);
            if (IsNetworkOrDevicePath(fullPath))
            {
                reason = "A private directory is unsupported on a network path.";
                return false;
            }

            if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(
                    OwnerAndSystemOnly,
                    SddlRevision1,
                    out var security,
                    IntPtr.Zero))
            {
                reason = "Could not build directory permissions. Win32 error " + Marshal.GetLastWin32Error() + ".";
                return false;
            }

            try
            {
                if (!TryOpen(
                        ToNtPath(fullPath),
                        IntPtr.Zero,
                        GenericRead | Synchronize | FileListDirectory | FileAddFile | FileAddSubdirectory,
                        FileDirectoryFile | FileOpenReparsePoint | FileOpenForBackupIntent | FileSynchronousIoNonAlert,
                        FileCreate,
                        ShareReadWrite,
                        out handle,
                        out reason,
                        security))
                    return false;
            }
            finally
            {
                LocalFree(security);
            }

            if (!VerifyOpenedObject(handle, "directory", out identity, out reason))
                return false;
            if (!GetVolumeInformationByHandleW(
                    handle, IntPtr.Zero, 0, IntPtr.Zero, IntPtr.Zero, out var volumeFlags, IntPtr.Zero, 0)
                || (volumeFlags & FilePersistentAcls) == 0)
                reason = "The temporary path is on a file system without access permissions.";
            else if (TryGetFinalPath(handle, out finalPath))
                return true;
            else
                reason = "The private directory path could not be resolved.";

            handle.Dispose();
            handle = null;
            RemoveDirectoryW(fullPath);
            return false;
        }

        /// <summary>Creates or opens a child directory relative to an already opened directory.</summary>
        internal static bool TryOpenRelativeDirectory(
            SafeFileHandle parent,
            string name,
            bool createNew,
            out SafeFileHandle handle,
            out OpenH264WindowsFileIdentity identity,
            out string reason)
        {
            handle = null;
            identity = default;
            reason = "";
            if (!IsSimpleName(name, out reason))
                return false;

            var disposition = createNew ? FileCreate : FileOpen;
            if (!TryOpen(
                    name,
                    parent.DangerousGetHandle(),
                    GenericRead | Delete | Synchronize | FileListDirectory | FileAddFile | FileAddSubdirectory,
                    FileDirectoryFile | FileOpenReparsePoint | FileOpenForBackupIntent | FileSynchronousIoNonAlert,
                    disposition,
                    ShareAll,
                    out handle,
                    out reason))
                return false;

            return VerifyOpenedObject(handle, "directory", out identity, out reason);
        }

        /// <summary>Opens a child directory while retaining a replacement-blocking handle.</summary>
        internal static bool TryOpenRelativeLockedDirectory(
            SafeFileHandle parent,
            string name,
            out SafeFileHandle handle,
            out OpenH264WindowsFileIdentity identity,
            out string reason)
        {
            handle = null;
            identity = default;
            reason = "";
            if (!IsSimpleName(name, out reason))
                return false;

            if (!TryOpen(
                    name,
                    parent.DangerousGetHandle(),
                    GenericRead | Synchronize | FileListDirectory | FileAddFile | FileAddSubdirectory,
                    FileDirectoryFile | FileOpenReparsePoint | FileOpenForBackupIntent | FileSynchronousIoNonAlert,
                    FileOpen,
                    ShareReadWrite,
                    out handle,
                    out reason))
                return false;

            return VerifyOpenedObject(handle, "directory", out identity, out reason);
        }

        /// <summary>Opens a child directory with the minimal access needed for a relative rename.</summary>
        internal static bool TryOpenRelativeRenameDirectory(
            SafeFileHandle parent,
            string name,
            out SafeFileHandle handle,
            out OpenH264WindowsFileIdentity identity,
            out string reason)
        {
            handle = null;
            identity = default;
            reason = "";
            if (!IsSimpleName(name, out reason))
                return false;

            if (!TryOpen(
                    name,
                    parent.DangerousGetHandle(),
                    FileTraverse | FileReadAttributes | FileAddFile | Synchronize,
                    FileDirectoryFile | FileOpenReparsePoint | FileOpenForBackupIntent | FileSynchronousIoNonAlert,
                    FileOpen,
                    ShareAll,
                    out handle,
                    out reason))
                return false;

            return VerifyOpenedObject(handle, "directory", out identity, out reason);
        }

        /// <summary>Creates or opens a child file relative to an already opened directory.</summary>
        internal static bool TryOpenRelativeFile(
            SafeFileHandle parent,
            string name,
            bool createNew,
            out SafeFileHandle handle,
            out OpenH264WindowsFileIdentity identity,
            out string reason,
            uint shareMode = ShareAll)
        {
            handle = null;
            identity = default;
            reason = "";
            if (!IsSimpleName(name, out reason))
                return false;

            var disposition = createNew ? FileCreate : FileOpen;
            if (!TryOpen(
                    name,
                    parent.DangerousGetHandle(),
                    GenericRead | GenericWrite | Delete | Synchronize,
                    FileNonDirectoryFile | FileOpenReparsePoint | FileOpenForBackupIntent | FileSynchronousIoNonAlert,
                    disposition,
                    shareMode,
                    out handle,
                    out reason))
                return false;

            return VerifyOpenedObject(handle, "file", out identity, out reason);
        }

        /// <summary>Creates a child file while denying other processes write and delete sharing.</summary>
        internal static bool TryCreateProtectedRelativeFile(
            SafeFileHandle parent,
            string name,
            out SafeFileHandle handle,
            out OpenH264WindowsFileIdentity identity,
            out string reason)
            => TryOpenRelativeFile(
                parent,
                name,
                createNew: true,
                out handle,
                out identity,
                out reason,
                ShareRead);

        /// <summary>Checks identity and rejects a reparse point after a native open.</summary>
        private static bool VerifyOpenedObject(
            SafeFileHandle handle,
            string objectType,
            out OpenH264WindowsFileIdentity identity,
            out string reason)
        {
            if (!TryGetIdentity(handle, out identity, out reason))
            {
                handle.Dispose();
                handle = null;
                return false;
            }

            if (identity.IsReparsePoint)
            {
                handle.Dispose();
                handle = null;
                reason = "The opened " + objectType + " is a reparse point.";
                return false;
            }

            return true;
        }

        /// <summary>Validates that a child name cannot escape its parent handle.</summary>
        private static bool IsSimpleName(string name, out string reason)
        {
            reason = "";
            if (string.IsNullOrWhiteSpace(name)
                || name == "."
                || name == ".."
                || name.IndexOfAny(new[] { '\\', '/', ':' }) >= 0)
            {
                reason = "Only a single relative file or directory name is allowed.";
                return false;
            }

            return true;
        }

        /// <summary>Converts a local Win32 path to an NT object-manager path.</summary>
        /// <summary>Rejects network/device namespaces while allowing local extended paths.</summary>
        private static bool IsNetworkOrDevicePath(string path)
            => path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)
                || (path.StartsWith(@"\\?\", StringComparison.Ordinal)
                    && !IsLocalExtendedPath(path))
                || path.StartsWith(@"\\.\", StringComparison.OrdinalIgnoreCase)
                || (path.StartsWith(@"\\", StringComparison.Ordinal)
                    && !path.StartsWith(@"\\?\", StringComparison.Ordinal)
                    && !path.StartsWith(@"\\.\", StringComparison.Ordinal));

        /// <summary>Recognizes only drive-letter local extended-length paths.</summary>
        private static bool IsLocalExtendedPath(string path)
            => path.Length >= 7
                && ((path[4] >= 'A' && path[4] <= 'Z') || (path[4] >= 'a' && path[4] <= 'z'))
                && path[5] == ':'
                && path[6] == '\\';

        /// <summary>Converts ordinary and local extended paths to NT object-manager paths.</summary>
        private static string ToNtPath(string path)
            => path.StartsWith(@"\\?\", StringComparison.Ordinal)
                ? @"\??\" + path.Substring(4)
                : @"\??\" + path;

        /// <summary>Opens an object with NtCreateFile using an optional parent handle.</summary>
        private static bool TryOpen(
            string name,
            IntPtr rootDirectory,
            uint access,
            uint options,
            uint disposition,
            uint shareMode,
            out SafeFileHandle handle,
            out string reason,
            IntPtr securityDescriptor = default)
        {
            handle = null;
            reason = "";
            using var nativeName = new NativeName(name);
            var attributes = new ObjectAttributes
            {
                Length = (uint)Marshal.SizeOf<ObjectAttributes>(),
                RootDirectory = rootDirectory,
                ObjectName = nativeName.Structure,
                Attributes = 0x00000040,
                SecurityDescriptor = securityDescriptor
            };
            var status = NtCreateFile(
                out var rawHandle,
                access,
                ref attributes,
                out _,
                IntPtr.Zero,
                0,
                shareMode,
                disposition,
                options,
                IntPtr.Zero,
                0);
            if (status < 0)
            {
                reason = $"Native open failed with NTSTATUS 0x{status:X8}.";
                return false;
            }

            handle = new SafeFileHandle(rawHandle, ownsHandle: true);
            return true;
        }

        /// <summary>Reads the volume and file index for an opened object.</summary>
        private static bool TryGetIdentity(
            SafeFileHandle handle,
            out OpenH264WindowsFileIdentity identity,
            out string reason)
        {
            reason = "";
            if (!GetFileInformationByHandle(handle, out var information))
            {
                identity = default;
                reason = "Could not read file identity. Win32 error " + Marshal.GetLastWin32Error() + ".";
                return false;
            }

            identity = new OpenH264WindowsFileIdentity(
                information.VolumeSerialNumber,
                information.FileIndexHigh,
                information.FileIndexLow,
                (information.FileAttributes & FileAttributeReparsePoint) != 0);
            return true;
        }

        /// <summary>Reads the final path of an opened root for ancestor-reparse rejection.</summary>
        private static bool TryGetFinalPath(SafeFileHandle handle, out string path)
        {
            path = "";
            var capacity = 512;
            while (capacity <= 32768)
            {
                var buffer = new StringBuilder(capacity);
                var length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
                if (length == 0)
                    return false;
                if (length < buffer.Capacity)
                {
                    path = NormalizeFinalPath(buffer.ToString());
                    return true;
                }

                capacity = checked((int)length + 1);
            }

            return false;
        }

        /// <summary>Compares local paths after removing Windows final-path prefixes.</summary>
        private static bool PathsEqual(string expected, string actual)
            => string.Equals(
                NormalizeFinalPath(expected).TrimEnd('\\'),
                NormalizeFinalPath(actual).TrimEnd('\\'),
                StringComparison.OrdinalIgnoreCase);

        /// <summary>Normalizes a Win32 final path into the ordinary local-path form.</summary>
        private static string NormalizeFinalPath(string path)
        {
            if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
                return @"\\" + path.Substring(8);
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal))
                return path.Substring(4);
            return path;
        }
    }
}
