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
            var source = Read("Scripts/ros2forunity/windows/humble/validate_r2fu_runtime_package_sections/checks_runtime.py");
            var boundaries = Slice(source, "def check_package_boundaries", "\n\ndef core_runtime_has_forbidden_tokens");

            Check(!boundaries.Contains("\"\\n\".join", StringComparison.Ordinal),
                "164-30A-3: core SDK runtime boundary scan uses early exit instead of concatenating all files");
        }

        private static void VerifyHumbleBuildAndInspectFastPaths()
        {
            var builder = Read("Scripts/ros2forunity/windows/humble/build_r2fu_runtime_package.py");
            var inspect = Read("Scripts/ros2forunity/windows/humble/inspect_r2fu_runtime_artifact.py");
            var ensureMeta = Slice(builder, "def ensure_generated_meta", "\n\ndef write_generated_metas");
            var cachedInventory = Slice(inspect, "def read_cached_inventory", "\n\ndef write_inventory");

            Check(!ensureMeta.Contains("path_exists(meta)", StringComparison.Ordinal),
                "164-30B-1: Humble meta generation reuses rglob results instead of statting each meta path");
            Check(!cachedInventory.Contains("except Exception:", StringComparison.Ordinal),
                "164-30B-3: Humble artifact inspect validates repo root and does not swallow filesystem errors");
        }

        private static void VerifyHumbleAdapterAndSmokeFastPaths()
        {
            var adapterValidator = Read("Scripts/ros2forunity/windows/humble/validate_ros2forunity_package.py");
            var textBoundaries = Slice(adapterValidator, "def check_text_boundaries", "\n\ndef check_sample_assets");

            Check(!textBoundaries.Contains("runtime_inventory = RUNTIME_INVENTORY.read_text", StringComparison.Ordinal)
                  && !textBoundaries.Contains("+ \"\\n\" + runtime_inventory", StringComparison.Ordinal),
                "164-30C-1: Humble adapter public-doc text scan excludes generated runtime inventory");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("\"--phase164-30\"", StringComparison.Ordinal), "164-30E-1: validation registry exposes Phase164-30");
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
