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
            var source = Read("Scripts/smoke/ros2/phase127_r2fu_real_project_acceptance.py");
            var waitForSubscription = PythonSourceMethod(source, "def wait_for_subscription(");
            var echoUnityTick = PythonSourceMethod(source, "def echo_unity_tick(");

            Check(!waitForSubscription.Contains("time.sleep(2)", StringComparison.Ordinal),
                "164-52B-2: subscription wait sleeps only until the remaining deadline");
            Check(!echoUnityTick.Contains("time.sleep(2)", StringComparison.Ordinal),
                "164-52B-3: echo retry sleep is configurable instead of hardcoded");
        }

        private static void VerifyHumblePackageValidationCachesTextReads()
        {
            var source = Read("Scripts/ros2forunity/windows/humble/validate_ros2forunity_package.py");
            var textBoundaries = PythonSourceMethod(source, "def check_text_boundaries(results: list[CheckResult]) -> None:");

            Check(!textBoundaries.Contains("combined =", StringComparison.Ordinal)
                  && !textBoundaries.Contains("MANIFEST.read_text", StringComparison.Ordinal),
                "164-52C-2: Humble text boundary checks avoid duplicate reads and concatenated scans");
        }

        private static void VerifyManualSmokeCachesReflectionAndHandlesAllLocalDistroEntrypoints()
        {
            var source = Read("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase127R2FURealProjectSmoke.cs");
            var parsedSmoke = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(
                source,
                Microsoft.CodeAnalysis.CSharp.CSharpParseOptions.Default.WithPreprocessorSymbols(
                    "UNITY_EDITOR", "UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR_WIN")).GetRoot();
            var batchRunnerClass = System.Linq.Enumerable.FirstOrDefault(
                System.Linq.Enumerable.OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax>(parsedSmoke.DescendantNodes()),
                c => c.Identifier.ValueText == "BatchRunner");
            var ensureExecutorNode = batchRunnerClass == null
                ? null
                : System.Linq.Enumerable.FirstOrDefault(
                    System.Linq.Enumerable.OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>(batchRunnerClass.DescendantNodes()),
                    m => m.Identifier.ValueText == "EnsureExecutorStarted");
            var ensureExecutor = ensureExecutorNode?.ToFullString() ?? string.Empty;

            Check(ensureExecutorNode != null
                  && !ensureExecutor.Contains("typeof(ROS2UnityComponent).GetMethod", StringComparison.Ordinal),
                "164-52E-2: Phase127 batch smoke does not reflect in the editor update loop");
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
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("\"--phase164-52\"", StringComparison.Ordinal), "164-52F-1: validation registry exposes Phase164-52");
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
