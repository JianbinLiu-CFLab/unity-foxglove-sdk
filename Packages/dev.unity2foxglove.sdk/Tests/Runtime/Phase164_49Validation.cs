using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_49Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-49 Tests ---");
            _passed = 0;

            VerifySchemaRegistryCachesGeneratedSchemas();
            VerifySchemaInfoWriterCountsInSinglePass();
            VerifyGenerationValidatorMaterializesTopicGroups();
            VerifyRoslynReferenceCacheAndHasherOptimizations();
            VerifyRegistry();

            Console.WriteLine("Phase 164-49: " + _passed + " checks passed.\n");
        }

        private static void VerifySchemaRegistryCachesGeneratedSchemas()
        {
            // 164-49A-1..2 migrated to ReplaySchemaSidecarAndSystemInfoStructuralContractTests.FoxRunSchemaCacheCountingValidationAndHashingOptimizationsHold.
        }

        private static void VerifySchemaInfoWriterCountsInSinglePass()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxRunSchemaInfoWriter.cs");
            var generate = SourceMethod(source, "public static string GenerateSource(FoxRunCanonicalManifest manifest)");
            var verify = SourceMethod(source, "public static FoxRunSchemaInfoVerification VerifyGeneratedInfo(");

            // Positive checks migrated to ReplaySchemaSidecarAndSystemInfoStructuralContractTests.FoxRunSchemaCacheCountingValidationAndHashingOptimizationsHold.
            Check(!source.Contains("using System.Linq;", StringComparison.Ordinal)
                  && !generate.Contains(".Sum(", StringComparison.Ordinal)
                  && !verify.Contains(".Sum(", StringComparison.Ordinal),
                "164-49B-1: schema-info source generation reuses one manifest count pass");
            Check(!source.Contains("private static string StringLiteral(", StringComparison.Ordinal),
                "164-49B-3: string literal emission appends directly to the caller builder");
        }

        private static void VerifyGenerationValidatorMaterializesTopicGroups()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunDescriptor/FoxRunGenerationModelValidator.cs");
            var validate = SourceMethod(source, "ValidateTopicGroups");

            // Positive checks migrated to ReplaySchemaSidecarAndSystemInfoStructuralContractTests.FoxRunSchemaCacheCountingValidationAndHashingOptimizationsHold.
            Check(!validate.Contains("private static void ValidateDirectionalJsonNames", StringComparison.Ordinal)
                  && !validate.Contains("private static bool HasMixedSchedule", StringComparison.Ordinal),
                "164-49C-1: ValidateTopicGroups materializes each group once before repeated checks");
        }

        private static void VerifyRoslynReferenceCacheAndHasherOptimizations()
        {
            // 164-49D-1 and positive 164-49D-2 checks migrated to ReplaySchemaSidecarAndSystemInfoStructuralContractTests.FoxRunSchemaCacheCountingValidationAndHashingOptimizationsHold.
            var hasher = Read("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxRunManifest/FoxRunManifestHasher.cs");
            var sha = SourceMethod(hasher, "public static string Sha256Hex(string canonicalJson)");

            Check(!sha.Contains("b.ToString(\"x2\")", StringComparison.Ordinal)
                  && !sha.Contains("new StringBuilder(hash.Length * 2)", StringComparison.Ordinal),
                "164-49D-2: FoxRun manifest hashing avoids per-byte string formatting");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("\"--phase164-49\"", StringComparison.Ordinal)
                  && PhaseValidationRegistry.DefaultValidations(false)
                      .Any(item => item.Flag == "--phase164-49"),
                "164-49E-1: validation registry executes Phase164-49 in the default lane");
        }

        private static string SourceMethod(string source, string signature)
            => PhaseValidationSourceHelpers.SourceMethod(source, signature);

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
