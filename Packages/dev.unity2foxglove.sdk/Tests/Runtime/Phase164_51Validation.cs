using System;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_51Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-51 Tests ---");
            _passed = 0;

            VerifyDataLoaderBuildsChannelIndexesInOnePass();
            VerifyDataLoaderUsesNullFilterSentinels();
            VerifyDecodedIteratorUsesCachedRegistry();
            VerifyR2fuRuntimeSelectionCachesPackageScans();
            VerifyRegistry();

            Console.WriteLine("Phase 164-51: " + _passed + " checks passed.\n");
        }

        private static void VerifyDataLoaderBuildsChannelIndexesInOnePass()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs");
            var initialize = SourceMethod(source, "public McapDataLoaderInitialization Initialize()");

            Check(!initialize.Contains("BuildChannelMap(_reader.Channels)", StringComparison.Ordinal)
                  && !initialize.Contains("BuildQueryMaps(_reader.Channels", StringComparison.Ordinal),
                "164-51A-1: DataLoader initialization builds channel and query maps together");
            Check(!source.Contains("private static Dictionary<ushort, McapChannel> BuildChannelMap", StringComparison.Ordinal)
                  && !source.Contains("private static void BuildQueryMaps", StringComparison.Ordinal),
                "164-51A-2: DataLoader no longer keeps duplicate channel-map passes");
        }

        private static void VerifyDataLoaderUsesNullFilterSentinels()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs");
            var backfill = SourceMethod(source, "public IReadOnlyList<McapDataLoaderMessage> GetBackfill(");

            Check(!backfill.Contains("query = query ?? new McapDataLoaderBackfillQuery", StringComparison.Ordinal),
                "164-51B-1: DataLoader backfill keeps null query as the no-filter sentinel");
        }

        private static void VerifyDecodedIteratorUsesCachedRegistry()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/DataLoader/McapDataLoader.cs");
            var decodedIterator = SourceMethod(source, "public IEnumerable<McapDecodedMessage> CreateDecodedIterator(");

            Check(!decodedIterator.Contains("CreateDecodeRegistry(options)", StringComparison.Ordinal),
                "164-51C-1: eager decoded iterator reuses the cached decoder registry");
        }

        private static void VerifyR2fuRuntimeSelectionCachesPackageScans()
        {
            var source = Read("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs");

            Check(!source.Contains("Regex.Matches", StringComparison.Ordinal),
                "164-51D-2: manifest runtime package discovery avoids regex matching");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("\"--phase164-51\"", StringComparison.Ordinal), "164-51E-1: validation registry exposes Phase164-51");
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
