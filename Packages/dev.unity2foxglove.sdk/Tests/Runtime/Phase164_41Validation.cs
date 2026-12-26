using System;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_41Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-41 Tests ---");
            _passed = 0;

            VerifyCoreSmokeModuleAndSourceCaches();
            VerifyPhase110ImportUsesSharedLoader();
            VerifyRegistry();

            Console.WriteLine("Phase 164-41: " + _passed + " checks passed.\n");
        }

        private static void VerifyCoreSmokeModuleAndSourceCaches()
        {
            // 164-41A-1..3 and 164-41B-1 migrated to FoxRunProviderDescriptorQosAndWebSocketStructuralContractTests and RuntimePhase16433To16448TransformCursorAndCoreContractsTests.
        }

        private static void VerifyPhase110ImportUsesSharedLoader()
        {
            // 164-41B-2 migrated to RuntimePhase16433To16448TransformCursorAndCoreContractsTests.
        }

        private static void VerifyRegistry()
        {
            // 164-41C-1..2 migrated to RuntimePhase16433To16448TransformCursorAndCoreContractsTests and FoxRunProviderDescriptorQosAndWebSocketStructuralContractTests.
        }

        private static string PythonFunction(string source, string signature)
        {
            var lines = source.Replace("\r\n", "\n").Split('\n');
            var startLine = -1;
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].Length >= signature.Length
                    && string.Equals(lines[i].Substring(0, signature.Length), signature, StringComparison.Ordinal))
                {
                    startLine = i;
                    break;
                }
            }
            if (startLine < 0)
                throw new Exception("[FAIL] missing Python function: " + signature);

            var endLine = lines.Length;
            for (var i = startLine + 1; i < lines.Length; i++)
            {
                if (lines[i].Length >= 8
                    && string.Equals(lines[i].Substring(0, 8), "    def ", StringComparison.Ordinal))
                {
                    endLine = i;
                    break;
                }
            }
            return string.Join("\n", lines, startLine, endLine - startLine);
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
