// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Runtime.InteropServices;
using Unity.FoxgloveSDK.Core;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    public sealed class FoxgloveAssetRegistryTests
    {
        /// <summary>The asset root rejects escaped paths, missing files, directories, and oversized files.</summary>
        [Fact]
        public void ResolveRejectsUnsupportedPathsAndFilesOverTheByteLimit()
        {
            var root = Directory.CreateTempSubdirectory("foxglove-asset-limits-");
            try
            {
                root.CreateSubdirectory("subdir");
                File.WriteAllBytes(Path.Combine(root.FullName, "big.bin"), new byte[100]);
                var registry = new FoxgloveAssetRegistry();
                registry.RegisterRoot("asset://test/", root.FullName, maxBytes: 10);

                Assert.False(registry.TryResolve("asset://test/../outside", out _, out _));
                Assert.False(registry.TryResolve("asset://test/nonexistent_file_xyz_123", out _, out _));
                Assert.False(registry.TryResolve("asset://test/subdir", out _, out _));
                Assert.False(registry.TryResolve("asset://test/big.bin", out _, out _));
            }
            finally
            {
                root.Delete(recursive: true);
            }
        }

        /// <summary>The longest registered prefix wins, and a prefix matches only whole path segments.</summary>
        [Fact]
        public void ResolveUsesTheLongestPrefixOfWholeSegments()
        {
            var temporary = Directory.CreateTempSubdirectory("foxglove-asset-prefix-");
            try
            {
                var registry = new FoxgloveAssetRegistry();
                foreach (var prefix in new[] { "assets", "assets-other", "assets/models" })
                {
                    var root = temporary.CreateSubdirectory(prefix.Replace('/', '-'));
                    File.WriteAllText(Path.Combine(root.FullName, "file.bin"), prefix);
                    registry.RegisterRoot(prefix, root.FullName);
                }

                foreach (var prefix in new[] { "assets", "assets-other", "assets/models" })
                {
                    Assert.True(registry.TryResolve(prefix + "/file.bin", out var path, out var error), error);
                    Assert.Equal(prefix, File.ReadAllText(path));
                }
                Assert.False(registry.TryResolve("assets-unknown/file.bin", out _, out _));
            }
            finally
            {
                temporary.Delete(recursive: true);
            }
        }

        [Fact]
        public void TryReadSucceedsWhileAnotherWriterHoldsSharedHandle()
        {
            var root = Directory.CreateTempSubdirectory("foxglove-asset-shared-write-");
            try
            {
                var path = Path.Combine(root.FullName, "live.bin");
                var expected = new byte[] { 1, 2, 3, 4, 5 };
                using var writer = new FileStream(
                    path,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.ReadWrite | FileShare.Delete);
                writer.Write(expected, 0, expected.Length);
                writer.Flush();

                var registry = new FoxgloveAssetRegistry();
                registry.RegisterRoot("asset://live/", root.FullName);

                Assert.True(registry.TryRead("asset://live/live.bin", out var actual, out var error), error);
                Assert.Null(error);
                Assert.Equal(expected, actual);
            }
            finally
            {
                root.Delete(recursive: true);
            }
        }

        [Fact]
        public void TryReadRejectsHardLinkInsideRegisteredRoot()
        {
            var temporary = Path.Combine(
                Path.GetTempPath(),
                "foxglove-asset-hardlink-" + Guid.NewGuid().ToString("N"));
            var allowed = Path.Combine(temporary, "allowed");
            var outside = Path.Combine(temporary, "outside");
            var source = Path.Combine(outside, "secret.bin");
            var link = Path.Combine(allowed, "leak.bin");
            Directory.CreateDirectory(allowed);
            Directory.CreateDirectory(outside);
            File.WriteAllText(source, "outside");
            try
            {
                Assert.True(TryCreateFileHardLink(link, source));
                var registry = new FoxgloveAssetRegistry();
                registry.RegisterRoot("asset://allowed/", allowed);

                Assert.False(
                    registry.TryRead(
                        "asset://allowed/leak.bin",
                        out var bytes,
                        out var error));
                Assert.Null(bytes);
                Assert.Contains("hard link", error, StringComparison.OrdinalIgnoreCase);
            }
            finally
            {
                if (File.Exists(link))
                    File.Delete(link);
                if (Directory.Exists(temporary))
                    Directory.Delete(temporary, recursive: true);
            }
        }

        [Fact]
        public void TryReadRejectsLinkedRegisteredRootWithoutFollowingIt()
        {
            var temporary = Path.Combine(
                Path.GetTempPath(),
                "foxglove-asset-root-link-" + Guid.NewGuid().ToString("N"));
            var actual = Path.Combine(temporary, "actual");
            var link = Path.Combine(temporary, "linked-root");
            Directory.CreateDirectory(actual);
            File.WriteAllText(Path.Combine(actual, "asset.bin"), "inside");
            try
            {
                Assert.True(TryCreateDirectoryLink(link, actual));
                var registry = new FoxgloveAssetRegistry();
                registry.RegisterRoot("asset://linked/", link);

                Assert.False(
                    registry.TryRead(
                        "asset://linked/asset.bin",
                        out var bytes,
                        out var error),
                    error);
                Assert.Null(bytes);
            }
            finally
            {
                if (Directory.Exists(link))
                    Directory.Delete(link);
                if (Directory.Exists(temporary))
                    Directory.Delete(temporary, recursive: true);
            }
        }

        [Fact]
        public void TryReadRejectsDirectoryLinkOutsideRegisteredRoot()
        {
            var temporary = Path.Combine(
                Path.GetTempPath(),
                "foxglove-asset-link-" + Guid.NewGuid().ToString("N"));
            var allowed = Path.Combine(temporary, "allowed");
            var outside = Path.Combine(temporary, "outside");
            var link = Path.Combine(allowed, "escape");
            Directory.CreateDirectory(allowed);
            Directory.CreateDirectory(outside);
            File.WriteAllText(Path.Combine(outside, "secret.bin"), "outside");
            try
            {
                Assert.True(TryCreateDirectoryLink(link, outside));
                var registry = new FoxgloveAssetRegistry();
                registry.RegisterRoot("asset://allowed/", allowed);

                Assert.False(
                    registry.TryRead(
                        "asset://allowed/escape/secret.bin",
                        out var bytes,
                        out var error));
                Assert.Null(bytes);
                Assert.Contains("reparse", error, StringComparison.OrdinalIgnoreCase);
            }
            finally
            {
                if (Directory.Exists(link))
                    Directory.Delete(link);
                if (Directory.Exists(temporary))
                    Directory.Delete(temporary, recursive: true);
            }
        }

        [Fact]
        public void OpenedFileOutsidePinnedRegisteredRootIsRejected()
        {
            var temporary = Path.Combine(
                Path.GetTempPath(),
                "foxglove-asset-opened-path-" + Guid.NewGuid().ToString("N"));
            var allowed = Path.Combine(temporary, "allowed");
            var outside = Path.Combine(temporary, "outside");
            var source = Path.Combine(outside, "secret.bin");
            Directory.CreateDirectory(allowed);
            Directory.CreateDirectory(outside);
            File.WriteAllText(source, "outside");
            try
            {
                Assert.True(
                    FoxgloveAssetRegistry.TryOpenAssetRootHandle(
                        allowed,
                        out var rootHandle,
                        out var rootError),
                    rootError);
                using (rootHandle)
                using (var stream = new FileStream(
                           source,
                           FileMode.Open,
                           FileAccess.Read,
                           FileShare.ReadWrite | FileShare.Delete))
                {
                    Assert.False(
                        FoxgloveAssetRegistry.TryRequireOpenedFileWithinRoot(
                            rootHandle,
                            stream.SafeFileHandle,
                            out var error));
                    Assert.Contains("registered root", error, StringComparison.OrdinalIgnoreCase);
                }
            }
            finally
            {
                if (Directory.Exists(temporary))
                    Directory.Delete(temporary, recursive: true);
            }
        }

        private static bool TryCreateDirectoryLink(string link, string target)
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                return CreateSymbolicLink(link, target, 0x1 | 0x2);
            return Symlink(target, link) == 0;
        }

        private static bool TryCreateFileHardLink(string link, string target)
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                return CreateHardLink(link, target, IntPtr.Zero);
            return Link(target, link) == 0;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool CreateSymbolicLink(
            string symbolicFileName,
            string targetFileName,
            int flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CreateHardLink(
            string fileName,
            string existingFileName,
            IntPtr securityAttributes);

        [DllImport("libc", EntryPoint = "symlink", SetLastError = true)]
        private static extern int Symlink(string target, string linkPath);

        [DllImport("libc", EntryPoint = "link", SetLastError = true)]
        private static extern int Link(string target, string linkPath);
    }
}
