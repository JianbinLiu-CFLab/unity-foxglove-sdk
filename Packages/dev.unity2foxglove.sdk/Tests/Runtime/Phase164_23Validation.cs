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
            var source = Read("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunCodeGenerator.cs");
            var scanner = Read("Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunAssemblyScanner.cs");
            // Anchor the overload with a stable body statement that is not
            // itself one of the assertions below; tuple formatting is not
            // part of the selector.
            var generate = PhaseValidationSourceHelpers.SourceMethodContaining(
                source,
                "GenerateSourceFiles",
                "var byClass = scan.ByClass;");
            var combined = PhaseValidationSourceHelpers.SourceMethod(scanner, "private static FoxRunAndServiceScanResult ScanFoxRunMembersAndServices");
            var sharedTraversal = PhaseValidationSourceHelpers.SourceMethod(scanner, "private static void VisitLoadedFoxRunComponentTypes");

            Check(generate.Contains("var editorScan = ScanFoxRunMembersAndServices(ignoreReflectionTypeLoadExceptions: false);", StringComparison.Ordinal)
                  && generate.Contains("var scan = editorScan.FoxRun;", StringComparison.Ordinal)
                  && generate.Contains("var serviceScan = editorScan.Services;", StringComparison.Ordinal)
                  && generate.Contains("foxRunTypes = editorScan.FoxRunTypes;", StringComparison.Ordinal)
                   && !generate.Contains("ScanFoxRunMembers(ignoreReflectionTypeLoadExceptions: true);", StringComparison.Ordinal)
                   && !generate.Contains("ScanFoxServiceMethods(ignoreReflectionTypeLoadExceptions: true);", StringComparison.Ordinal),
                "164-23B-1: source-file generation uses one fail-closed combined FoxRun/FoxService reflection scan");
            Check(combined.Contains("VisitLoadedFoxRunComponentTypes(ignoreReflectionTypeLoadExceptions", StringComparison.Ordinal)
                  && Count(sharedTraversal, "AppDomain.CurrentDomain.GetAssemblies()") == 1
                  && sharedTraversal.Contains("ReflectionTypeLoadException", StringComparison.Ordinal)
                  && combined.Contains("var members = ScanType(type);", StringComparison.Ordinal)
                  && combined.Contains("var methods = ScanServiceType(type);", StringComparison.Ordinal)
                  && combined.Contains("BuildFoxServiceScanResult(serviceEntries)", StringComparison.Ordinal),
                "164-23B-2: combined scan collects members and services inside the shared assembly/type traversal");
        }

        private static void VerifyPayloadExprAvoidsJsonNameList()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/PublishDispatchEmitter.cs");
            var payloadExpr = PhaseValidationSourceHelpers.SourceMethod(source, "private static string PayloadExpr");

            Check(payloadExpr.Contains("fields[j].JsonFieldName", StringComparison.Ordinal)
                  && !payloadExpr.Contains("fields.Select", StringComparison.Ordinal)
                  && !payloadExpr.Contains("jsonNames", StringComparison.Ordinal)
                  && !payloadExpr.Contains(".ToList()", StringComparison.Ordinal),
                "164-23C-1: payload expression emission avoids intermediate JSON-name list allocation");
        }

        private static void VerifySourceGeneratorFreshnessUsesHashCompare()
        {
            var validator = Read("Scripts/package/validate_source_generator_dll.py");

            Check(validator.Contains("built_hash = sha256(built_artifacts[name])", StringComparison.Ordinal)
                  && validator.Contains("checked_hash = sha256(checked_in)", StringComparison.Ordinal)
                  && validator.Contains("if built_hash != checked_hash:", StringComparison.Ordinal)
                  && !validator.Contains("read_bytes() !=", StringComparison.Ordinal),
                "164-23D-1: source generator freshness validator avoids redundant full-DLL byte reads");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            var project = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            Check(registry.Contains("\"--phase164-23\"", StringComparison.Ordinal)
                  && PhaseValidationRegistry.DefaultValidations(false)
                      .Any(item => item.Flag == "--phase164-23"),
                "164-23E-1: validation registry executes Phase164-23 in the default lane");
            Check(project.Contains("Phase164_23Validation.cs", StringComparison.Ordinal), "164-23E-2: runtime validation project compiles Phase164-23");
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

        private static int Count(string haystack, string needle)
        {
            var count = 0;
            var index = 0;
            while ((index = haystack.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
            {
                count++;
                index += needle.Length;
            }
            return count;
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
