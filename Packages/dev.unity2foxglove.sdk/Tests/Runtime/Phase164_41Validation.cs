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
            var source = Read("Scripts/smoke/test_core_smoke_scripts.py");
            var loader = PythonFunction(source, "def load_smoke_module(");

            // Positive 164-41A-1/A-3/B-1 and 164-41C-2 checks migrated to FoxRunProviderDescriptorQosAndWebSocketStructuralContractTests.CoreSmokeLoaderAndSourceCacheContractsHold.
            Check(!loader.Contains("original_path = list(sys.path)", StringComparison.Ordinal)
                  && !loader.Contains("sys.path[:] = original_path", StringComparison.Ordinal),
                "164-41A-2: core smoke loader avoids full sys.path list-copy restore");
        }

        private static void VerifyPhase110ImportUsesSharedLoader()
        {
            var source = Read("Scripts/smoke/test_core_smoke_scripts.py");
            var test = PythonFunction(source, "    def test_phase110_import_does_not_exit_when_ros2_env_helper_is_missing");

            Check(!test.Contains("original_path = list(sys.path)", StringComparison.Ordinal)
                  && !test.Contains("sys.path = [entry for entry in sys.path", StringComparison.Ordinal),
                "164-41B-2: Phase110 import test no longer duplicates sys.path copy/filter logic");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("\"--phase164-41\"", StringComparison.Ordinal), "164-41C-1: validation registry exposes Phase164-41");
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
