using System;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_37Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-37 Tests ---");
            _passed = 0;

            VerifyUnitySampleAssetTestsCacheRepoRoot();
            VerifyPhase17ScansOnlyTextCandidates();
            VerifyPhase16AvoidsPassingPathSortsAndUnneededReplace();
            VerifyRegistry();

            Console.WriteLine("Phase 164-37: " + _passed + " checks passed.\n");
        }

        private static void VerifyUnitySampleAssetTestsCacheRepoRoot()
        {
            // 164-37A-1..2 migrated to RuntimeHarnessAndValidationCacheContractsTests.
        }

        private static void VerifyPhase17ScansOnlyTextCandidates()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase17Validation.cs");
            // 164-37B-1..2 migrated to RuntimeHarnessAndValidationCacheContractsTests.
            Check(!source.Contains("var allFiles = Directory.GetFiles(dir, \"*\", SearchOption.AllDirectories)", StringComparison.Ordinal),
                "164-37B-3: Phase17 no longer materializes every sample file before filtering");
        }

        private static void VerifyPhase16AvoidsPassingPathSortsAndUnneededReplace()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/Phase16Validation.cs");
            var pythonDocs = MethodBody(source, "static void ValidatePythonDocstrings(string repoRoot)");
            // 164-37D-1, 164-37D-3, and positive check in 164-37D-2 migrated to RuntimeHarnessAndValidationCacheContractsTests.
            Check(!pythonDocs.Contains(".OrderBy(path => path", StringComparison.Ordinal),
                "164-37D-2: Phase16 streams Python docstring validation without sorting all files");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            // 164-37E-2 migrated to RuntimeHarnessAndValidationCacheContractsTests.
            Check(registry.Contains("\"--phase164-37\"", StringComparison.Ordinal), "164-37E-1: validation registry exposes Phase164-37");
        }

        private static string MethodBody(string source, string signature)
        {
            var declaration = PhaseValidationSourceHelpers.SourceMethod(source, signature);
            var method = SyntaxFactory.ParseMemberDeclaration(declaration)
                as MethodDeclarationSyntax;
            return method?.Body?.ToString() ?? throw new InvalidOperationException("Expected a block body: " + signature);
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
