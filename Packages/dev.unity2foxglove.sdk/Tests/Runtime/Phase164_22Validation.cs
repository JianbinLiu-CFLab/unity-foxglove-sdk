using System;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_22Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-22 Tests ---");
            _passed = 0;

            VerifyTopicMetadataHasherIsReused();
            VerifyCanonicalTypesFlowToEmitter();
            VerifySourceFileWriteSkipsLengthMismatches();
            VerifyRegistry();

            Console.WriteLine("Phase 164-22: " + _passed + " checks passed.\n");
        }

        private static void VerifyTopicMetadataHasherIsReused()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/TopicMetadataEmitter.cs");
            var hash = PhaseValidationSourceHelpers.SourceMethod(source, "public static string Sha256Hex(string value)");

            Check(!hash.Contains("using var sha = SHA256.Create();", StringComparison.Ordinal),
                "164-22A-2: topic fingerprinting avoids per-topic SHA256 allocation");
        }

        private static void VerifyCanonicalTypesFlowToEmitter()
        {
            var metadata = Read("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/TopicMetadataEmitter.cs");
            var canonicalShape = PhaseValidationSourceHelpers.SourceMethod(metadata, "internal static string CanonicalTopicShape");

            Check(!canonicalShape.Contains("NormalizeTypeName(field.TypeName)", StringComparison.Ordinal),
                "164-22C-2: topic shape fingerprinting avoids re-normalizing field type names");
        }

        private static void VerifySourceFileWriteSkipsLengthMismatches()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunCodeGenerator.cs");
            var write = PhaseValidationSourceHelpers.SourceMethod(source, "private static bool WriteSourceFileIfChanged");

            Check(!write.Contains("File.ReadAllBytes(path).SequenceEqual(bytes)", StringComparison.Ordinal),
                "164-22D-1: generated file equality check avoids reading whole files before a length match");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("\"--phase164-22\"", StringComparison.Ordinal)
                  && PhaseValidationRegistry.DefaultValidations(false)
                      .Any(item => item.Flag == "--phase164-22"),
                "164-22E-1: validation registry executes Phase164-22 in the default lane");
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
