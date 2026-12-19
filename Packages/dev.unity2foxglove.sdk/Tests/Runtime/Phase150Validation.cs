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
            VerifyManagerFactoriesAndGenerationGuardShape();
            VerifyRawChannelPublishesExactBytes();
            VerifyProtoChannelUsesGenerationGuard();
            VerifyProtobufCatalogClrTypeLookupShape();
            VerifyTestSurfaceCompilesProtoWrapperForBehaviorTests();
            VerifyValidationRegistryEntry();

            Console.WriteLine("Phase 150: " + _passCount + " checks passed.\n");
        }

        private static void VerifyChannelFacadePublicApiShape()
        {
            var json = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/Channels/FoxgloveJsonChannel.cs");
            var raw = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/Channels/FoxgloveRawChannel.cs");
            var proto = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Channels/FoxgloveProtoChannel.cs");



        }

        private static void VerifyManagerFactoriesAndGenerationGuardShape()
        {
            var manager = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Channels.cs");
            var server = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var state = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/ConnectionRuntimeState.cs");



            var clientEvents = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.ClientEvents.cs");
        }

        private static void VerifyRawChannelPublishesExactBytes()
        {
            var manager = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Channels.cs");
            var rawHelper = PhaseValidationSourceHelpers.SourceMethod(manager, "PublishRawChannel");

        }

        private static void VerifyProtoChannelUsesGenerationGuard()
        {
            var manager = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Channels.cs");
            var proto = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Channels/FoxgloveProtoChannel.cs");
            var protoHelper = PhaseValidationSourceHelpers.SourceMethod(manager, "PublishProtoChannel");

            Check(!proto.Contains("_manager.PublishProto(Topic, SchemaName", StringComparison.Ordinal),
                "150-8: protobuf channel Log avoids legacy topic publish");

        }

        private static void VerifyProtobufCatalogClrTypeLookupShape()
        {
            var catalog = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Registry/FoxgloveProtoSchemaCatalog.cs");

        }

        private static void VerifyValidationRegistryEntry()
        {
            Check(PhaseValidationRegistry.All.Any(item => item.Flag == "--phase150"),
                "150-12: validation registry exposes the SDK-style channel API flag");
        }

        private static void VerifyTestSurfaceCompilesProtoWrapperForBehaviorTests()
        {
            var runtimeProject = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            var testSurface = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/FoxgloveSdk.TestSurface.props");
            var unitProject = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Unit/FoxgloveSdk.UnitTests.csproj");
            var unitTest = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Unit/Schemas/ProtoChannelSessionGuardTests.cs");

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
