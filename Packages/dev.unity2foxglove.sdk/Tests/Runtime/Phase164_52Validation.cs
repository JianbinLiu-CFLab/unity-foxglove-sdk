using System;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_52Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-52 Tests ---");
            _passed = 0;

            VerifyRealProjectSmokeUsesBoundedWaits();
            VerifyHumblePackageValidationCachesTextReads();
            VerifyManualSmokeCachesReflectionAndHandlesAllLocalDistroEntrypoints();
            VerifyRegistry();

            Console.WriteLine("Phase 164-52: " + _passed + " checks passed.\n");
        }

        private static void VerifyRealProjectSmokeUsesBoundedWaits()
        {
            // 164-52B-2..3 migrated to RuntimePhase16449To1648SchemaSessionAndTransportContractsTests.
        }

        private static void VerifyHumblePackageValidationCachesTextReads()
        {
            // 164-52C-2 migrated to RuntimePhase16449To1648SchemaSessionAndTransportContractsTests.
        }

        private static void VerifyManualSmokeCachesReflectionAndHandlesAllLocalDistroEntrypoints()
        {
            var source = Read("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase127R2FURealProjectSmoke.cs");
            // 164-52E-2 migrated to RuntimePhase16449To1648SchemaSessionAndTransportContractsTests.
            var syntaxRoot = CSharpSyntaxTree.ParseText(
                source,
                CSharpParseOptions.Default.WithPreprocessorSymbols(
                    "UNITY_EDITOR",
                    "UNITY_EDITOR_WIN",
                    "UNITY2FOXGLOVE_ROS2_FOR_UNITY")).GetRoot();
            Check(CountAstExpression(syntaxRoot, "normalized.Contains(\"ros2_humble\")") == 2
                  && CountAstExpression(syntaxRoot, "normalized.Contains(\"ros2_jazzy\")") == 2
                  && CountAstExpression(syntaxRoot, "normalized.Contains(\"ros2_lyrical\")") == 2,
                "164-52E-3: Phase127 PATH guard recognizes all local ROS2 distro entrypoints");
        }

        private static void VerifyRegistry()
        {
            // 164-52F-1 migrated to RuntimePhase16449To1648SchemaSessionAndTransportContractsTests.
        }

        private static int CountAstExpression(Microsoft.CodeAnalysis.SyntaxNode root, string expression)
        {
            var expected = SyntaxFactory.ParseExpression(expression);
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(call => SyntaxFactory.AreEquivalent(call, expected));
        }

        private static string SourceMethod(string source, string signature)
            => PhaseValidationSourceHelpers.SourceMethod(source, signature);

        private static string PythonSourceMethod(string source, string signature)
        {
            var matches = Regex.Matches(source, Regex.Escape(signature), RegexOptions.CultureInvariant);
            if (matches.Count != 1)
                throw new InvalidOperationException("Could not resolve exactly one Python function for: " + signature);

            var start = matches[0].Index;
            var nextMatch = Regex.Match(source.Substring(start + signature.Length), @"\ndef ", RegexOptions.CultureInvariant);
            return !nextMatch.Success
                ? source.Substring(start)
                : source.Substring(start, signature.Length + nextMatch.Index);
        }

        private static string Read(string relativePath)
            => relativePath.EndsWith(".py", StringComparison.Ordinal)
                ? PhaseValidationSourceHelpers.ReadSplitPythonSource(relativePath)
                : PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new Exception("[FAIL] " + label);
            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
