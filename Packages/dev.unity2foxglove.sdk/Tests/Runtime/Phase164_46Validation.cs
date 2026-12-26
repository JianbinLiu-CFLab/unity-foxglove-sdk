using System;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_46Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-46 Tests ---");
            _passed = 0;

            VerifySessionOptimizationContracts();
            VerifyRegistry();

            Console.WriteLine("Phase 164-46: " + _passed + " checks passed.\n");
        }

        private static void VerifySessionOptimizationContracts()
        {
            var subscriptions = Read("Packages/dev.unity2foxglove.sdk/Runtime/Core/Registries/SubscriptionRegistry.cs");
            var clientPublish = Read("Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/SessionClientPublishHandler.cs");
            var graph = Read("Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/SessionGraphHandler.cs");
            var session = Read("Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/FoxgloveSession.cs");

            var trySingle = SourceMethod(subscriptions, "TryAddSubscription(uint clientId, uint subscriptionId, uint channelId, out string error)");
            var addSingle = SourceMethod(subscriptions, "AddSubscription(uint clientId, uint subscriptionId, uint channelId)");
            var removeClient = SourceMethod(clientPublish, "RemoveClient(uint clientId)");
            var broadcast = SourceMethod(graph, "BroadcastUpdate()");

            // Positive checks in 164-46A-1..4 and 164-46C-2 migrated to McapReplayRemoteAndDecodeRegistryContractsTests.
            Check(!trySingle.Contains("new[]", StringComparison.Ordinal)
                  && !addSingle.Contains("new[]", StringComparison.Ordinal),
                "164-46A-1: single subscription add path avoids wrapper-array allocation");
            Check(!removeClient.Contains(".Where(", StringComparison.Ordinal)
                  && !removeClient.Contains(".ToList(", StringComparison.Ordinal),
                "164-46A-2: client-published channel removal avoids LINQ allocations");
            Check(!broadcast.Contains("_graph.GetSubscribers()", StringComparison.Ordinal),
                "164-46A-3: graph broadcasts avoid allocating subscriber snapshots");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("\"--phase164-46\"", StringComparison.Ordinal), "164-46C-1: validation registry exposes Phase164-46");
        }

        private static string SourceMethod(string source, string signature)
            => PhaseValidationSourceHelpers.RequiredSourceMethod(source, signature);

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
