using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_23Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-23 Tests ---");
            _passed = 0;

            VerifyRoslynCandidateScanIsSinglePass();
            VerifySourceMethodContainingFailsClosed();
            VerifyEditorFallbackUsesCombinedScan();
            VerifyPayloadExprAvoidsJsonNameList();
            VerifySourceGeneratorFreshnessUsesHashCompare();
            VerifyRegistry();

            Console.WriteLine("Phase 164-23: " + _passed + " checks passed.\n");
        }

        private static void VerifyRoslynCandidateScanIsSinglePass()
        {
            var source = PhaseValidationSourceHelpers.ReadFoxgloveLogSourceGeneratorSources();
            var isCandidate = PhaseValidationSourceHelpers.SourceMethod(source, "private static bool IsFoxRunCandidate(SyntaxNode node)");
            var serviceCandidate = PhaseValidationSourceHelpers.SourceMethod(source, "private static bool IsServiceCandidate(SyntaxNode node)");
            var extractMember = PhaseValidationSourceHelpers.SourceMethod(source, "private static MemberData ExtractMember(");

            var isCandidateNode = SyntaxFactory.ParseMemberDeclaration(isCandidate) as MethodDeclarationSyntax;
            var serviceCandidateNode = SyntaxFactory.ParseMemberDeclaration(serviceCandidate) as MethodDeclarationSyntax;
            var extractMemberNode = SyntaxFactory.ParseMemberDeclaration(extractMember) as MethodDeclarationSyntax;

            var wrongEqualZero = SyntaxFactory.ParseMemberDeclaration(
                "private static bool WrongEqualZero(SyntaxNode node) => node is MethodDeclarationSyntax method && method.AttributeLists.Count == 0;")
                as MethodDeclarationSyntax;
            var wrongGreaterOrEqualZero = SyntaxFactory.ParseMemberDeclaration(
                "private static bool WrongGreaterOrEqualZero(SyntaxNode node) => node is FieldDeclarationSyntax field && field.AttributeLists.Count >= 0;")
                as MethodDeclarationSyntax;

            Check(isCandidateNode != null && serviceCandidateNode != null
                  && wrongEqualZero != null && wrongGreaterOrEqualZero != null
                  && MatchesAttributedCandidateConjunction(isCandidateNode, "FieldDeclarationSyntax")
                  && MatchesAttributedCandidateConjunction(isCandidateNode, "PropertyDeclarationSyntax")
                  && MatchesAttributedCandidateConjunction(serviceCandidateNode, "MethodDeclarationSyntax")
                  && !MatchesAttributedCandidateConjunction(wrongEqualZero, "MethodDeclarationSyntax")
                  && !MatchesAttributedCandidateConjunction(wrongGreaterOrEqualZero, "FieldDeclarationSyntax"),
                "164-23A-1: Roslyn candidate predicates admit attributed fields, properties, and service methods");
            Check(extractMemberNode != null
                  && extractMemberNode.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>()
                      .Any(c => c.Expression.ToString().EndsWith("AttributeClass", StringComparison.Ordinal)
                          && c.WhenNotNull.ToString().StartsWith(".ToDisplayString()", StringComparison.Ordinal))
                  && extractMemberNode.DescendantNodes().OfType<IdentifierNameSyntax>()
                      .Any(id => id.Identifier.ValueText == "AttrFullName")
                  && extractMemberNode.DescendantNodes().OfType<IdentifierNameSyntax>()
                      .Any(id => id.Identifier.ValueText == "MessageAttrFullName")
                  && extractMemberNode.DescendantNodes().OfType<IdentifierNameSyntax>()
                      .Any(id => id.Identifier.ValueText == "FieldAttrFullName"),
                "164-23A-2: semantic extraction resolves canonical FoxRun and aggregate attribute metadata");
        }

        private static void VerifySourceMethodContainingFailsClosed()
        {
            var missingMarker = false;
            try
            {
                PhaseValidationSourceHelpers.SourceMethodContaining(
                    "class Demo { private void Build() { return; } }",
                    "Build",
                    "missing marker;");
            }
            catch (InvalidOperationException)
            {
                missingMarker = true;
            }

            var ambiguousMarker = false;
            try
            {
                PhaseValidationSourceHelpers.SourceMethodContaining(
                    "class Demo { private void Build() { return; } private void Build(int value) { return; } }",
                    "Build",
                    "return;");
            }
            catch (InvalidOperationException)
            {
                ambiguousMarker = true;
            }

            Check(missingMarker && ambiguousMarker,
                "164-23A-3: source method selectors fail closed when a marker is missing or ambiguous");
        }

        private static void VerifyEditorFallbackUsesCombinedScan()
        {
            // 164-23B-1..2 migrated to SmokeReflectionPerfAndTimelineOptimizationStructuralContractTests and RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests.
        }

        private static void VerifyPayloadExprAvoidsJsonNameList()
        {
            // 164-23C-1 migrated to RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests.
        }

        private static void VerifySourceGeneratorFreshnessUsesHashCompare()
        {
            // 164-23D-1 migrated to RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests.
        }

        private static void VerifyRegistry()
        {
            // Source registry string check migrated to RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests.
            Check(PhaseValidationRegistry.DefaultValidations(false)
                      .Any(item => item.Flag == "--phase164-23"),
                "164-23E-1: validation registry executes Phase164-23 in the default lane");
            // 164-23E-2 covered by the runtime csproj itself.
        }

        private static bool MatchesAttributedCandidateConjunction(MethodDeclarationSyntax method, string declarationTypeName)
        {
            foreach (var conjunction in method.DescendantNodes().OfType<BinaryExpressionSyntax>()
                         .Where(bin => bin.IsKind(SyntaxKind.LogicalAndExpression)))
            {
                if (conjunction.Left is not IsPatternExpressionSyntax isPattern
                    || isPattern.Pattern is not DeclarationPatternSyntax declPattern
                    || declPattern.Type.ToString() != declarationTypeName
                    || declPattern.Designation is not SingleVariableDesignationSyntax variable)
                {
                    continue;
                }

                if (conjunction.Right is BinaryExpressionSyntax comparison
                    && comparison.IsKind(SyntaxKind.GreaterThanExpression)
                    && SyntaxFactory.AreEquivalent(
                        comparison.Left,
                        SyntaxFactory.ParseExpression(variable.Identifier.ValueText + ".AttributeLists.Count"))
                    && SyntaxFactory.AreEquivalent(comparison.Right, SyntaxFactory.ParseExpression("0")))
                {
                    return true;
                }
            }

            return false;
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
