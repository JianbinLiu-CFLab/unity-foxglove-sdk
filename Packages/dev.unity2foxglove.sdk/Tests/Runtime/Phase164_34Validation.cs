using System;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_34Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-34 Tests ---");
            _passed = 0;

            VerifyTransformPublisherResolvesPoseOncePerTick();
            VerifyRigidWorldToLocalUsesClosedFormInverse();
            VerifyMazeBuilderReusesNeighbourList();
            VerifyRegistry();

            Console.WriteLine("Phase 164-34: " + _passed + " checks passed.\n");
        }

        private static void VerifyTransformPublisherResolvesPoseOncePerTick()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveTransformPublisher.cs");
            var update = MethodBody(source, "protected override void Update()");

            Check(!update.Contains("var message = CreateMessage(unixNs);", StringComparison.Ordinal),
                "164-34A-2: transform publisher no longer creates FrameTransformMessage before knowing the output path");

            var createMessage = MethodBody(source, "private FrameTransformMessage CreateMessage(ulong unixNs, UVector3 pos, UQuaternion rot)");
            Check(!createMessage.Contains("ResolveTransform(", StringComparison.Ordinal),
                "164-34A-4: transform payload builders do not resolve the transform a second time");
            Check(!update.Contains("gameObject.name", StringComparison.Ordinal),
                "173-077B: transform publisher hot path uses cached object name instead of gameObject.name");
        }

        private static void VerifyRigidWorldToLocalUsesClosedFormInverse()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/CoordinateConverterFloat3.cs");
            var method = MethodBody(source, "public static float4x4 RigidWorldToLocal(Vector3 position, Quaternion rotation)");

            Check(!method.Contains("math.inverse", StringComparison.Ordinal),
                "164-34B-2: rigid world-to-local avoids full matrix inversion");
        }

        private static void VerifyMazeBuilderReusesNeighbourList()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Samples~/Virtual LiDAR Maze Demo/Phase138MazeBuilder.cs");
            var build = MethodBody(source, "public static GameObject Build(int cellsX, int cellsZ, float cellSize,");

            Check(!build.Contains("while (stack.Count > 0)\r\n            {\r\n                var (cx, cz) = stack.Peek();\r\n\r\n                // Collect unvisited neighbours\r\n                var neighbours = new List", StringComparison.Ordinal)
                  && !build.Contains("while (stack.Count > 0)\n            {\n                var (cx, cz) = stack.Peek();\n\n                // Collect unvisited neighbours\n                var neighbours = new List", StringComparison.Ordinal),
                "164-34D-2: maze DFS does not allocate the neighbour list inside the loop");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("\"--phase164-34\"", StringComparison.Ordinal), "164-34E-1: validation registry exposes Phase164-34");
        }

        private static string MethodBody(string source, string signature)
        {
            var declaration = PhaseValidationSourceHelpers.SourceMethodWithPreprocessorSymbols(
                source, signature, "UNITY_5_3_OR_NEWER", "UNITY_EDITOR");
            var method = SyntaxFactory.ParseMemberDeclaration(declaration)
                as MethodDeclarationSyntax;
            return method?.Body?.ToString() ?? throw new InvalidOperationException("Expected a block body: " + signature);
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
