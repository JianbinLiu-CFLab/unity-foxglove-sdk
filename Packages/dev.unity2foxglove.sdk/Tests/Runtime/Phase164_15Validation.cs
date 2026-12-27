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
            var source = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraCaptureResources.cs");
            var ensure = PhaseValidationSourceHelpers.SourceMethod(source, "public void Ensure");

            Check(!ensure.Contains("CopyFrom(_sourceCamera)", StringComparison.Ordinal),
                "architecture guard: 164-15A-2: capture Ensure delegates camera property sync instead of copying every frame");
            Check(!ensure.Contains("&& !_sourceCameraResolved", StringComparison.Ordinal),
                "architecture guard: 164-15A-5: capture resources re-probe Unity-null source cameras and destroy edit-mode objects immediately");
        }

        private static void VerifyReadbackTimingUsesSmallRingBuffer()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraReadbackTiming.cs");

            Check(!source.Contains("Dictionary<ulong, long>", StringComparison.Ordinal)
                  && !source.Contains("lock (", StringComparison.Ordinal),
                "architecture guard: 164-15B-2: camera readback timing avoids dictionary and lock overhead");
        }

        private static void VerifyVideoReadbackUsesReusableRgbScratch()
        {
            var pipeline = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraVideoPublishPipeline.cs");
            var publisherVideo = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Video.cs");
            var submit = PhaseValidationSourceHelpers.SourceMethodContaining(
                pipeline,
                "SubmitVideoFrame",
                "frameBytes.CopyTo(_rgbScratch)");
            var source = PhaseValidationSourceHelpers.SourceMethod(publisherVideo, "public void CopyTo");

            Check(!pipeline.Contains("EnsureRgbScratch(int length)", StringComparison.Ordinal),
                "architecture guard: 164-15C-1: video publish pipeline owns a reusable RGB scratch buffer");
            Check(!submit.Contains("frameBytes.ToArray()", StringComparison.Ordinal),
                "architecture guard: 164-15C-2: video submit path copies readback bytes into reusable scratch without per-frame array allocation");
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
            var pipeline = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraJpegPublishPipeline.cs");

            Check(!pipeline.Contains("frameBytes.ToArray()", StringComparison.Ordinal),
                "architecture guard: 164-15D-2: JPEG queue contract still treats the supplied RGB buffer as the owned worker input");
        }

        private static void VerifyCameraInfoEditorUsesKnownTypeCache()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraInfoPublisherEditor.cs");
            var get = PhaseValidationSourceHelpers.SourceMethod(source, "private static System.Type GetObjectFieldType");

            Check(!get.Contains("switch (property.name)", StringComparison.Ordinal),
                "architecture guard: 164-15E-2: camera info editor avoids repeated switch and type lookups for known fields");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(registry.Contains("\"--phase164-15\"", StringComparison.Ordinal), "architecture guard: 164-15F-1: validation registry exposes Phase164-15");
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
