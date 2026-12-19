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
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Core/Assets/FoxgloveAssetRegistry.cs");
            var tryResolve = PhaseValidationSourceHelpers.SourceMethod(source, "private bool TryResolve(");
            var tryRead = PhaseValidationSourceHelpers.SourceMethod(source, "private static bool TryReadResolvedFile(");

            Check(!tryResolve.Contains("private static bool TryReadResolvedFile(", StringComparison.Ordinal)
                  && !source.Contains("using System.Linq;", StringComparison.Ordinal)
                  && !tryResolve.Contains(".OrderByDescending", StringComparison.Ordinal)
                  && !tryResolve.Contains(".ToList()", StringComparison.Ordinal),
                "164-4A-1: asset URI resolution scans roots in-place without LINQ/list snapshots");
            Check(!tryRead.Contains("new byte[81920]", StringComparison.Ordinal),
                "164-4A-2: asset reads avoid fixed per-call 80 KB buffers");
        }

        private static void VerifyParameterPathsAvoidTransientCopies()
        {
            var store = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Core/Registries/FoxgloveParameterStore.cs");
            var parameters = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/FoxgloveSession.Parameters.cs");
            var setParameters = PhaseValidationSourceHelpers.SourceMethod(parameters, "private void HandleSetParameters(uint clientId, string json)");
            var broadcast = PhaseValidationSourceHelpers.SourceMethod(parameters, "public void BroadcastParameterValues(IEnumerable<string> parameterNames)");

            Check(!parameters.Contains("using System.Linq;", StringComparison.Ordinal)
                  && !setParameters.Contains(".Select", StringComparison.Ordinal)
                  && !setParameters.Contains(".Where", StringComparison.Ordinal),
                "164-4B-2: setParameters avoids LINQ chains");
            Check(!PhaseValidationSourceHelpers.SourceMethod(store, "public List<Parameter> GetWireParameters(IReadOnlyList<string> names)").Contains("requestedNames", StringComparison.Ordinal),
                "164-4B-3: parameter store has a no-copy IReadOnlyList wire lookup path");
            Check(!broadcast.Contains("new HashSet<string>()", StringComparison.Ordinal),
                "164-4B-4: parameter broadcasts reuse dedupe scratch collections");
        }

        private static void VerifyConnectionGraphBroadcastUsesScratchSubscribers()
        {
            var handler = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/SessionGraphHandler.cs");
            var broadcast = PhaseValidationSourceHelpers.SourceMethod(handler, "public void BroadcastUpdate()");

            Check(!broadcast.Contains("_graph.GetSubscribers()", StringComparison.Ordinal),
                "164-4C: graph broadcasts reuse a subscriber scratch list instead of allocating a subscriber snapshot");
        }

        private static void VerifyServiceDrainAvoidsEmptyListAllocations()
        {
            var session = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/FoxgloveSession.Services.cs");

            Check(!session.Contains("_services.GetPendingCalls()", StringComparison.Ordinal)
                  && !session.Contains("_services.DrainCompleted()", StringComparison.Ordinal),
                "164-4D: service drain reuses caller-owned pending/completed scratch lists");
        }

        private static void VerifyRegistry()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("\"--phase164-4\"", StringComparison.Ordinal), "164-4E-1: validation registry exposes Phase164-4");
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
