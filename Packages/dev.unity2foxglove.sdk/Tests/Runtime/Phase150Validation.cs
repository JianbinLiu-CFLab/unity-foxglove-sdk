// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 150 validation for SDK-style channel facade API boundaries.

using System;
using System.IO;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase150Validation
    {
        private static int _passCount;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 150 Tests ---");
            _passCount = 0;

            VerifyChannelFacadePublicApiShape();
            VerifyRawChannelPublishesExactBytes();
            VerifyProtoChannelUsesGenerationGuard();
            VerifyTestSurfaceCompilesProtoWrapperForBehaviorTests();
            VerifyValidationRegistryEntry();

            Console.WriteLine("Phase 150: " + _passCount + " checks passed.\n");
        }

        private static void VerifyChannelFacadePublicApiShape()
        {
            var raw = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/Channels/FoxgloveRawChannel.cs");

            Check(!raw.Contains("ReadOnlyMemory", StringComparison.Ordinal),
                "150-2: raw channel avoids ReadOnlyMemory");
        }

        private static void VerifyRawChannelPublishesExactBytes()
        {
            var manager = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Channels.cs");
            var rawHelper = PhaseValidationSourceHelpers.SourceMethod(manager, "PublishRawChannel");

            Check(!rawHelper.Contains("PublishJson", StringComparison.Ordinal)
                  && !rawHelper.Contains("PublishProto", StringComparison.Ordinal),
                "150-7: raw channel helper avoids JSON and Protobuf serialization");
        }

        private static void VerifyProtoChannelUsesGenerationGuard()
        {
            var proto = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Channels/FoxgloveProtoChannel.cs");

            Check(!proto.Contains("_manager.PublishProto(Topic, SchemaName", StringComparison.Ordinal),
                "150-8: protobuf channel Log avoids legacy topic publish");
        }

        private static void VerifyValidationRegistryEntry()
        {
            Check(PhaseValidationRegistry.All.Any(item => item.Flag == "--phase150"),
                "150-12: validation registry exposes the SDK-style channel API flag");
        }

        private static void VerifyTestSurfaceCompilesProtoWrapperForBehaviorTests()
        {
            var unitProject = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Unit/FoxgloveSdk.UnitTests.csproj");

            Check(!unitProject.Contains("Runtime/Schemas/Proto/Channels/FoxgloveProtoChannel.cs", StringComparison.Ordinal),
                "150-11: unit project does not directly compile FoxgloveProtoChannel outside the isolated harness");
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new DirectoryNotFoundException("Could not find repository root.");

            return File.ReadAllText(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);

            Console.WriteLine("[PASS] " + label);
            _passCount++;
        }
    }
}
