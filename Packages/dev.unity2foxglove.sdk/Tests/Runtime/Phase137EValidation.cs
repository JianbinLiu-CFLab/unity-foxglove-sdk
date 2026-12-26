// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 137E FoxgloveManagerEditor partial-class split guard.

using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase137EValidation.
    /// </summary>
    public static class Phase137EValidation
    {
        private static readonly string Dir =
            "Packages/dev.unity2foxglove.sdk/Editor/Manager";

        private static readonly string[] PartialFiles =
        {
            "FoxgloveManagerEditor.cs",
            "FoxgloveManagerEditor.DataTransport.cs",
            "FoxgloveManagerEditor.PublishData.cs",
            "FoxgloveManagerEditor.SubscribeData.cs",
            "FoxgloveManagerEditor.Mcap.cs",
            "FoxgloveManagerEditor.Diagnostics.cs",
            "FoxgloveManagerEditor.Security.cs",
            "FoxgloveManagerEditor.Helpers.cs",
            "FoxgloveManagerEditor.TerunServices.cs",
        };

        private static readonly string[] ProviderDrawerFiles =
        {
            "Packages/dev.unity2foxglove.ros2bridge/Editor/Ros2BridgeProviderDrawer.cs",
            "Packages/dev.unity2foxglove.ros2forunity/Editor/Native/TerunR2fuProviderDrawer.cs",
        };

        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 137E Tests ---");
            _passed = 0;

            VerifyFilesExist();

            Console.WriteLine("Phase 137E: " + _passed + " checks passed.\n");
        }

        private static void VerifyFilesExist()
        {
            foreach (var f in PartialFiles)
                Check(File.Exists(Path.Combine(Dir, f)), "137E-1: file exists: " + f);

            foreach (var file in ProviderDrawerFiles)
                Check(File.Exists(file), "137E-10: Provider drawer exists: " + Path.GetFileName(file));
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
            {
                Console.WriteLine("[FAIL] " + label);
                throw new InvalidOperationException("Phase 137E validation failed: " + label);
            }

            Console.WriteLine("[PASS] " + label);
            _passed++;
        }
    }
}
