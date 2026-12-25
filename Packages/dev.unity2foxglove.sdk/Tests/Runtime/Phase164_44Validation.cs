using System;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_44Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-44 Tests ---");
            _passed = 0;

            VerifyRegistryDispatchUsesFlagIndex();
            VerifyProgramUsesArgumentSetForContainsChecks();
            VerifySharedHelpersAvoidExtraLookupsAndAllocations();
            VerifyRegistry();

            Console.WriteLine("Phase 164-44: " + _passed + " checks passed.\n");
        }

        private static void VerifyRegistryDispatchUsesFlagIndex()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            var find = SourceMethod(source, "Find(IReadOnlyCollection<string> args)");
            var findAll = SourceMethod(source, "FindAll(IReadOnlyCollection<string> args)");

            Check(source.Contains("IReadOnlyDictionary<string, PhaseValidationCase> FlagIndex", StringComparison.Ordinal)
                  && source.Contains("flagIndex.TryAdd(flag, item)", StringComparison.Ordinal),
                "164-44A-1: phase validation registry builds an immutable flag index");
            Check(find.Contains("FlagIndex.TryGetValue(arg, out var validation)", StringComparison.Ordinal)
                  && !find.Contains("All.FirstOrDefault(item => item.Matches(args))", StringComparison.Ordinal),
                "164-44A-2: phase validation Find uses indexed lookup instead of scanning all cases");
            Check(findAll.Contains("FlagIndex.TryGetValue(arg, out var validation)", StringComparison.Ordinal)
                  && findAll.Contains("new HashSet<PhaseValidationCase>()", StringComparison.Ordinal)
                  && !findAll.Contains("All.Where(item => item.Matches(args))", StringComparison.Ordinal),
                "164-44A-3: phase validation FindAll uses indexed lookup and de-duplicates aliases");
        }

        private static void VerifyProgramUsesArgumentSetForContainsChecks()
        {
            // 164-44B-1..3 migrated to RuntimeHarnessAndValidationCacheContractsTests.
        }

        private static void VerifySharedHelpersAvoidExtraLookupsAndAllocations()
        {
            var reflection = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationReflectionHelpers.cs");
            var sourceHelpers = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationSourceHelpers.cs");
            var readCamera = SourceMethod(sourceHelpers, "ReadCameraPublisherSources()");
            // Positive checks in 164-44C-1..2 migrated to RuntimeHarnessAndValidationCacheContractsTests.
            Check(!reflection.Contains("TypeCache.ContainsKey(fullName)", StringComparison.Ordinal)
                  && !reflection.Contains("return TypeCache[fullName]", StringComparison.Ordinal),
                "164-44C-1: reflection helper miss path avoids redundant dictionary lookups");
            Check(!readCamera.Contains("string.Join(Environment.NewLine, files.Select(File.ReadAllText))", StringComparison.Ordinal),
                "164-44C-2: shared camera source reader avoids string.Join over read-all-text enumeration");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            // 164-44D-2 migrated to RuntimeHarnessAndValidationCacheContractsTests.
            Check(registry.Contains("\"--phase164-44\"", StringComparison.Ordinal), "164-44D-1: validation registry exposes Phase164-44");
        }

        private static string SourceMethod(string source, string signature)
            => PhaseValidationSourceHelpers.SourceMethod(source, signature);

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
