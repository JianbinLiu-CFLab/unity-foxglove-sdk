using System;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_19Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-19 Tests ---");
            _passed = 0;

            VerifyCdrWriterHotPathOptimizations();
            VerifyGeneratedSerializersUseCapacityHints();
            VerifyGeometryWritersExposeUncheckedInternalPath();
            VerifyRegistry();

            Console.WriteLine("Phase 164-19: " + _passed + " checks passed.\n");
        }

        private static void VerifyCdrWriterHotPathOptimizations()
        {
            var source = Read("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Cdr/Ros2CdrWriter.cs");
            var writeString = PhaseValidationSourceHelpers.SourceMethod(source, "public void WriteString");
            var align = PhaseValidationSourceHelpers.SourceMethod(source, "private void Align");
            var ensureCapacity = PhaseValidationSourceHelpers.SourceMethod(source, "private void EnsureCapacity");

            // Positive checks (164-19A-1..3) migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests.CdrWriterCapacityHintAndUncheckedGeometryContractsHold.
            Check(!writeString.Contains("Encoding.UTF8.GetMaxByteCount(value.Length)", StringComparison.Ordinal),
                "164-19A-1: CDR string writer uses exact UTF-8 capacity and back-patches the length");
            Check(!align.Contains("Array.Clear(_buffer, _position, padding)", StringComparison.Ordinal),
                "164-19A-2: CDR alignment padding uses span clearing");
            Check(!ensureCapacity.Contains("checked(_buffer.Length * 2)", StringComparison.Ordinal)
                  && !ensureCapacity.Contains("while (newLength < required)", StringComparison.Ordinal),
                "164-19A-3: CDR buffer growth computes the next capacity without overflow or a loop");
        }

        private static void VerifyGeneratedSerializersUseCapacityHints()
        {
            var generated = Read("Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2CdrGeneratedSerializers.g.cs");

            // 164-19B-1..2 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests.CdrWriterCapacityHintAndUncheckedGeometryContractsHold and test_cdr_capacity_hint_contracts.py.

            var protoVector3 = PhaseValidationSourceHelpers.SourceMethod(generated, "private static void WriteProtoVector3");
            var protoQuaternion = PhaseValidationSourceHelpers.SourceMethod(generated, "private static void WriteProtoQuaternion");
            var protoPose = PhaseValidationSourceHelpers.SourceMethod(generated, "private static void WriteProtoPose");
            Check(!protoVector3.Contains("if (writer == null)", StringComparison.Ordinal)
                  && !protoQuaternion.Contains("if (writer == null)", StringComparison.Ordinal)
                  && !protoPose.Contains("if (writer == null)", StringComparison.Ordinal),
                "164-19B-3: generated nested geometry helpers skip redundant writer null checks");
        }

        private static void VerifyGeometryWritersExposeUncheckedInternalPath()
        {
            // 164-19C-1..2 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests.CdrWriterCapacityHintAndUncheckedGeometryContractsHold.
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("\"--phase164-19\"", StringComparison.Ordinal), "164-19D-1: validation registry exposes Phase164-19");
            // 164-19D-2 migrated to HarnessCdrTimelineAndDataLoaderStructuralContractTests.CdrWriterCapacityHintAndUncheckedGeometryContractsHold.
        }

        private static string Read(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new Exception("[FAIL] " + label);
            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
