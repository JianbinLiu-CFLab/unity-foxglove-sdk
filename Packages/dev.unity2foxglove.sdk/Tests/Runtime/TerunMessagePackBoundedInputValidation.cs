// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Structural release gate for generated bounded transactional MessagePack input.

using System;

namespace Unity.FoxgloveSDK.Tests
{
    public static class TerunMessagePackBoundedInputValidation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Terun MessagePack bounded-input validation ---");
            _passed = 0;

            var input = Read("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/MessagePackInputDispatchEmitter.cs");
            Check(
                ContainsAll(
                    input,
                    "FoxgloveMsgPackReader",
                    "FoxgloveMsgPackReadLimits",
                    "IFoxgloveTransactionalInputSource",
                    "FoxgloveInput_TryStageTransaction",
                    "TryReserveInput",
                    "CommitOwnedInput"),
                "185C-1: generated input uses the one bounded reader and transactional reservation seam");

            var router = PhaseValidationSourceHelpers.ReadRegisteredCSharpSource(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Terun/TerunInputRouter.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Terun/Decomposed/TerunInputRouter/Dispatch.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Terun/Decomposed/TerunInputRouter/Lifetime.cs");
            Check(
                ContainsAll(
                    router,
                    "IFoxgloveTransactionalInputSource",
                    "TerunEncoding.MessagePack",
                    "FoxgloveInput_TryStageTransaction"),
                "185C-2: input routing dispatches MessagePack only through generated transactions");

            // 185C-3 migrated to TerunDescriptorManifestAndServiceEditorContractsTests.
            var project = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            Check(
                ContainsAll(
                    project,
                    "../../Runtime/Schemas/MsgPack/FoxgloveMsgPackReader.cs",
                    "../../Runtime/Schemas/MsgPack/FoxgloveMsgPackReadLimits.cs",
                    "../../Runtime/Components/Terun/Terun*.cs"),
                "185C-4: runtime validation explicitly compiles reader, limits, and transaction contracts");

            var ros2Input = Read("Packages/dev.unity2foxglove.ros2forunity/Editor/Native/Terun/Ros2InputDispatchEmitter.cs");
            Check(
                !ros2Input.Contains("msgpack", StringComparison.OrdinalIgnoreCase),
                "185C-5: ROS2 native input generation never inspects MessagePack bytes");

            var catalog = Read("Packages/dev.unity2foxglove.sdk/Runtime/Components/Terun/TerunSubscriptionCatalog.cs");
            Check(
                ContainsAll(
                    catalog,
                    "[\"publishTransportIds\"] = NullableArraySchema(\"string\")",
                    "[\"subscribeTransportId\"] = NullableTypeSchema(\"string\")",
                    "[\"typeShape\"] = NullableTypeSchema(\"object\")",
                    "[\"normalizedSchedule\"] = NullableTypeSchema(\"object\")",
                    "[\"anyOf\"] = new JArray(",
                    "TypeSchema(\"null\")"),
                "185C-6: subscription catalog schema declares null unions for every optional response value");

            var inputHub = Read("Packages/dev.unity2foxglove.sdk/Runtime/Components/Terun/FoxgloveInputHub.cs");
            Check(
                ContainsAll(
                    inputHub,
                    "result.Status != TerunInputDispatchStatus.UnknownTopic",
                    "result.Status != TerunInputDispatchStatus.Staged",
                    "!string.IsNullOrEmpty(result.Diagnostic)",
                    "WarnOnce(topic + \": \" + result.Diagnostic)"),
                "185C-7: input hub surfaces diagnostics when sibling staging is partial");

            Console.WriteLine("Terun MessagePack bounded input: " + _passed + " checks passed.\n");
        }

        private static string Read(string path) => TerunMessagePackPublicContractValidation.Read(path);
        private static bool ContainsAll(string source, params string[] values)
            => TerunMessagePackPublicContractValidation.ContainsAll(source, values);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);
            Console.WriteLine("[PASS] " + label);
            _passed++;
        }
    }
}
