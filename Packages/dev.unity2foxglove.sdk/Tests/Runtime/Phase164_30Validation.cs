using System;
using System.Collections.Generic;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_30Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-30 Tests ---");
            _passed = 0;

            VerifyHumbleRuntimeValidatorFastPaths();
            VerifyHumbleBuildAndInspectFastPaths();
            VerifyHumbleAdapterAndSmokeFastPaths();
            VerifyRegistry();

            Console.WriteLine("Phase 164-30: " + _passed + " checks passed.\n");
        }

        private static void VerifyHumbleRuntimeValidatorFastPaths()
        {
            // 164-30A-3 migrated to RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests.
        }

        private static void VerifyHumbleBuildAndInspectFastPaths()
        {
            // 164-30B-1 and 164-30B-3 migrated to RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests.
        }

        private static void VerifyHumbleAdapterAndSmokeFastPaths()
        {
            // 164-30C-1 migrated to RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests.
        }

        private static void VerifyRegistry()
        {
            // 164-30E-1 migrated to RuntimePhase16421To16430CodegenEditorAndHumbleContractsTests.
        }

        private static string Slice(string source, string startMarker, string endMarker)
        {
            var lines = source.Replace("\r\n", "\n").Split('\n');
            var startLine = -1;
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].StartsWith(startMarker, StringComparison.Ordinal))
                {
                    startLine = i;
                    break;
                }
            }

            if (startLine < 0)
                return string.Empty;

            var endPrefix = endMarker.TrimStart('\n');
            var endLine = lines.Length;
            for (var i = startLine + 1; i < lines.Length; i++)
            {
                if (lines[i].StartsWith(endPrefix, StringComparison.Ordinal))
                {
                    endLine = i;
                    break;
                }
            }

            return string.Join("\n", lines.Skip(startLine).Take(endLine - startLine));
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
