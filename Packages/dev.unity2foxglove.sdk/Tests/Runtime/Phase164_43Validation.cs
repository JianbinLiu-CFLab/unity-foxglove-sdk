using System;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_43Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-43 Tests ---");
            _passed = 0;

            VerifySchemaGeneratorsSkipIdenticalWrites();
            VerifyRegistry();

            Console.WriteLine("Phase 164-43: " + _passed + " checks passed.\n");
        }

        private static void VerifySchemaGeneratorsSkipIdenticalWrites()
        {
            var catalog = Read("Scripts/schema/generate_ros2_msg_schema_catalog.py");
            var catalogGenerate = PythonFunction(catalog, "def generate(");

            // Positive generator checks (164-43A-1, 164-43A-2, positive 164-43A-3, 164-43A-4) migrated to SchemaGeneratorMcapConformanceAndRos2ValidatorContractsTests.
            Check(!catalogGenerate.Contains("output.write_text(text", StringComparison.Ordinal),
                "164-43A-3: ROS2 msg catalog generation avoids direct output.write_text bypass");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("\"--phase164-43\"", StringComparison.Ordinal), "164-43B-1: validation registry exposes Phase164-43");
            // 164-43B-2 migrated to SchemaGeneratorMcapConformanceAndRos2ValidatorContractsTests.
        }

        private static string PythonFunction(string source, string signature)
        {
            var lines = source.Replace("\r\n", "\n").Split('\n');
            var startLine = -1;
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].StartsWith(signature, StringComparison.Ordinal))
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
                if (lines[i].StartsWith("def ", StringComparison.Ordinal))
                {
                    endLine = i;
                    break;
                }
            }

            return string.Join("\n", lines.Skip(startLine).Take(endLine - startLine));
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
