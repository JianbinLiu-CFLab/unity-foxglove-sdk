using System;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_34Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-34 Tests ---");
            _passed = 0;

            VerifyTransformPublisherResolvesPoseOncePerTick();
            VerifyRigidWorldToLocalUsesClosedFormInverse();
            VerifyMazeBuilderReusesNeighbourList();
            VerifyRegistry();

            Console.WriteLine("Phase 164-34: " + _passed + " checks passed.\n");
        }

        private static void VerifyTransformPublisherResolvesPoseOncePerTick()
        {
            // 164-34A-2, 164-34A-4, and 173-077B migrated to RuntimePhase16433To16448TransformCursorAndCoreContractsTests.
        }

        private static void VerifyRigidWorldToLocalUsesClosedFormInverse()
        {
            // 164-34B-2 migrated to RuntimePhase16433To16448TransformCursorAndCoreContractsTests.
        }

        private static void VerifyMazeBuilderReusesNeighbourList()
        {
            // 164-34D-2 migrated to RuntimePhase16433To16448TransformCursorAndCoreContractsTests.
        }

        private static void VerifyRegistry()
        {
            // 164-34E-1 migrated to RuntimePhase16433To16448TransformCursorAndCoreContractsTests.
        }

        private static string MethodBody(string source, string signature)
        {
            var declaration = PhaseValidationSourceHelpers.SourceMethodWithPreprocessorSymbols(
                source, signature, "UNITY_5_3_OR_NEWER", "UNITY_EDITOR");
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
