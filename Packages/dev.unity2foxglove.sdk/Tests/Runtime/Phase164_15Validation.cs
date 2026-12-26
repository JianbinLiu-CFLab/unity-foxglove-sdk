using System;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase164_15Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine("\n--- Phase 164-15 Tests ---");
            _passed = 0;

            VerifyCameraCaptureCopiesOnlyWhenDirty();
            VerifyReadbackTimingUsesSmallRingBuffer();
            VerifyVideoReadbackUsesReusableRgbScratch();
            VerifyJpegReadbackKeepsWorkerOwnedBufferBoundary();
            VerifyCameraInfoEditorUsesKnownTypeCache();
            VerifyRegistry();

            Console.WriteLine("Phase 164-15: " + _passed + " checks passed.\n");
        }

        private static void VerifyCameraCaptureCopiesOnlyWhenDirty()
        {
            // 164-15A-2 and 164-15A-5 migrated to RuntimePhase16411To16419HotPathAndCdrContractsTests.
        }

        private static void VerifyReadbackTimingUsesSmallRingBuffer()
        {
            // 164-15B-2 migrated to RuntimePhase16411To16419HotPathAndCdrContractsTests.
        }

        private static void VerifyVideoReadbackUsesReusableRgbScratch()
        {
            // 164-15C-1 and 164-15C-2 migrated to RuntimePhase16411To16419HotPathAndCdrContractsTests.
            var publisherVideo = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Video.cs");
            var source = PhaseValidationSourceHelpers.SourceMethod(publisherVideo, "public void CopyTo");
            var copyMethod = SyntaxFactory.ParseMemberDeclaration(source) as MethodDeclarationSyntax;
            var hasNativeCopy = copyMethod != null && copyMethod.DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .Any(call => SyntaxFactory.AreEquivalent(
                    call,
                    SyntaxFactory.ParseExpression("NativeArray<byte>.Copy(_data, 0, destination, 0, _data.Length)")));
            var hasLengthCheck = copyMethod != null && copyMethod.DescendantNodes()
                .OfType<BinaryExpressionSyntax>()
                .Any(bin => SyntaxFactory.AreEquivalent(
                    bin,
                    SyntaxFactory.ParseExpression("destination.Length < _data.Length")));
            Check(hasNativeCopy && hasLengthCheck,
                "architecture guard: 164-15C-3: camera video readback source copies directly from AsyncGPUReadback data");
        }

        private static void VerifyJpegReadbackKeepsWorkerOwnedBufferBoundary()
        {
            // 164-15D-2 migrated to RuntimePhase16411To16419HotPathAndCdrContractsTests.
        }

        private static void VerifyCameraInfoEditorUsesKnownTypeCache()
        {
            // 164-15E-2 migrated to RuntimePhase16411To16419HotPathAndCdrContractsTests.
        }

        private static void VerifyRegistry()
        {
            // 164-15F-1 migrated to RuntimePhase16411To16419HotPathAndCdrContractsTests.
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
