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

            VerifyPhase17ScansOnlyTextCandidates();
            VerifyPhase16AvoidsPassingPathSortsAndUnneededReplace();
            VerifyRegistry();

            Console.WriteLine("Phase 164-37: " + _passed + " checks passed.\n");
        }

        private static void VerifyPhase17ScansOnlyTextCandidates()
        {
            // 164-37B-1..3 migrated to RuntimeHarnessAndValidationCacheContractsTests and RuntimePhase16433To16448TransformCursorAndCoreContractsTests.
        }

        private static void VerifyPhase16AvoidsPassingPathSortsAndUnneededReplace()
        {
            // 164-37D-1..3 migrated to RuntimeHarnessAndValidationCacheContractsTests and RuntimePhase16433To16448TransformCursorAndCoreContractsTests.
        }

        private static void VerifyRegistry()
        {
            // 164-37E-1..2 migrated to RuntimePhase16433To16448TransformCursorAndCoreContractsTests and RuntimeHarnessAndValidationCacheContractsTests.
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
