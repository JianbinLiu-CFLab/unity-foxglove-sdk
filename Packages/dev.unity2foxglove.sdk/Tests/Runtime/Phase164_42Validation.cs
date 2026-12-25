using System;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_42Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-42 Tests ---");
            _passed = 0;

            VerifyRos2OptVendorPathCache();
            VerifyRegistry();

            Console.WriteLine("Phase 164-42: " + _passed + " checks passed.\n");
        }

        private static void VerifyRos2OptVendorPathCache()
        {
            // 164-42A-1..4 migrated to CursorBridgeAndPublishPanelContractsTests.
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("\"--phase164-42\"", StringComparison.Ordinal), "164-42B-1: validation registry exposes Phase164-42");
            // 164-42B-2 migrated to CursorBridgeAndPublishPanelContractsTests.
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
