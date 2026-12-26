using System;
using System.IO;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_4Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-4 Tests ---");
            _passed = 0;

            VerifyAssetRegistryAvoidsFetchAllocations();
            VerifyParameterPathsAvoidTransientCopies();
            VerifyConnectionGraphBroadcastUsesScratchSubscribers();
            VerifyServiceDrainAvoidsEmptyListAllocations();
            VerifyRegistry();

            Console.WriteLine("Phase 164-4: " + _passed + " checks passed.\n");
        }

        private static void VerifyAssetRegistryAvoidsFetchAllocations()
        {
            // 164-4A-1..2 migrated to RuntimePhase16449To1648SchemaSessionAndTransportContractsTests.
        }

        private static void VerifyParameterPathsAvoidTransientCopies()
        {
            // 164-4B-2 and 164-4B-4 migrated to RuntimePhase16449To1648SchemaSessionAndTransportContractsTests.
        }

        private static void VerifyConnectionGraphBroadcastUsesScratchSubscribers()
        {
            // 164-4C migrated to RuntimePhase16449To1648SchemaSessionAndTransportContractsTests.
        }

        private static void VerifyServiceDrainAvoidsEmptyListAllocations()
        {
            // 164-4D migrated to RuntimePhase16449To1648SchemaSessionAndTransportContractsTests.
        }

        private static void VerifyRegistry()
        {
            // 164-4E-1 migrated to RuntimePhase16449To1648SchemaSessionAndTransportContractsTests.
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = FindRepoRoot();
            return File.ReadAllText(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(
                        dir.FullName,
                        "Packages",
                        "dev.unity2foxglove.sdk",
                        "Tests",
                        "Runtime",
                        "FoxgloveSdk.Tests.csproj")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new InvalidOperationException("Could not locate repository root.");
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new Exception("[FAIL] " + label);
            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
