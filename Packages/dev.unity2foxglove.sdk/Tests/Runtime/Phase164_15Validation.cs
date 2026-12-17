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
            var sync = PhaseValidationSourceHelpers.SourceMethod(source, "private void SyncCaptureCameraIfDirty");

            Check(source.Contains("private bool _captureCameraDirty = true;", StringComparison.Ordinal)
                  && source.Contains("private Camera _lastCopiedSourceCamera;", StringComparison.Ordinal),
                "architecture guard: 164-15A-1: camera capture resources cache copied source-camera state");
            Check(ensure.Contains("SyncCaptureCameraIfDirty(width, height);", StringComparison.Ordinal)
                  && !ensure.Contains("CopyFrom(_sourceCamera)", StringComparison.Ordinal),
                "architecture guard: 164-15A-2: capture Ensure delegates camera property sync instead of copying every frame");
            Check(sync.Contains("_captureCamera.CopyFrom(_sourceCamera);", StringComparison.Ordinal)
                  && sync.Contains("Mathf.Approximately(_lastFieldOfView, _sourceCamera.fieldOfView)", StringComparison.Ordinal)
                  && sync.Contains("_lastBackgroundColor == _sourceCamera.backgroundColor", StringComparison.Ordinal)
                  && sync.Contains("_captureCameraDirty = false;", StringComparison.Ordinal),
                "architecture guard: 164-15A-3: capture camera CopyFrom is gated by dirty and property-change checks");
            Check(source.Contains("_captureCameraDirty = true;", StringComparison.Ordinal)
                  && source.Contains("_lastCopiedSourceCamera = null;", StringComparison.Ordinal),
                "architecture guard: 164-15A-4: capture resource recreation and cleanup invalidate the camera-copy cache");
            Check(ensure.Contains("if (_sourceCamera == null)", StringComparison.Ordinal)
                  && !ensure.Contains("&& !_sourceCameraResolved", StringComparison.Ordinal)
                  && source.Contains("Object.DestroyImmediate(target)", StringComparison.Ordinal),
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

            Check(pipeline.Contains("private byte[] _rgbScratch;", StringComparison.Ordinal)
                  && !pipeline.Contains("EnsureRgbScratch(int length)", StringComparison.Ordinal),
                "architecture guard: 164-15C-1: video publish pipeline owns a reusable RGB scratch buffer");
            Check(submit.Contains("if (_rgbScratch == null || _rgbScratch.Length != frameBytes.Length)", StringComparison.Ordinal)
                  && submit.Contains("frameBytes.CopyTo(_rgbScratch);", StringComparison.Ordinal)
                  && submit.Contains("var ownedFrameBytes = _rgbScratch;", StringComparison.Ordinal)
                  && !submit.Contains("frameBytes.ToArray()", StringComparison.Ordinal),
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
            Check(hasNativeCopy
                  && hasLengthCheck
                  && publisherVideo.Contains("private readonly NativeArray<byte> _data;", StringComparison.Ordinal),
                "architecture guard: 164-15C-3: camera video readback source copies directly from AsyncGPUReadback data");
        }

        private static void VerifyJpegReadbackKeepsWorkerOwnedBufferBoundary()
        {
            var jpeg = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveCameraPublisher.Jpeg.cs");
            var pipeline = Read("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraJpegPublishPipeline.cs");

            Check(jpeg.Contains("frameBytes ??= req.GetData<byte>().ToArray();", StringComparison.Ordinal),
                "architecture guard: 164-15D-1: async JPEG path keeps an owned readback byte array for worker lifetime safety");
            Check(pipeline.Contains("if (frameBytes == null)", StringComparison.Ordinal)
                  && pipeline.Contains("var request = new JpegEncodeRequest(", StringComparison.Ordinal)
                  && (pipeline.Contains("frameBytes,\r\n                identity,", StringComparison.Ordinal)
                      || pipeline.Contains("frameBytes,\n                identity,", StringComparison.Ordinal))
                  && !pipeline.Contains("frameBytes.ToArray()", StringComparison.Ordinal),
                "architecture guard: 164-15D-2: JPEG queue contract still treats the supplied RGB buffer as the owned worker input");
        }

        private static void VerifyCameraInfoEditorUsesKnownTypeCache()
        {
            var source = Read("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraInfoPublisherEditor.cs");
            var get = PhaseValidationSourceHelpers.SourceMethod(source, "private static System.Type GetObjectFieldType");

            Check(source.Contains("[\"_manager\"] = typeof(FoxgloveManager)", StringComparison.Ordinal)
                  && source.Contains("[\"_sourceCamera\"] = typeof(Camera)", StringComparison.Ordinal)
                  && source.Contains("[\"_imagePublisher\"] = typeof(FoxgloveCameraPublisher)", StringComparison.Ordinal)
                  && source.Contains("[\"_sensorUnitProfile\"] = typeof(SensorUnitProfile)", StringComparison.Ordinal),
                "architecture guard: 164-15E-1: camera info editor seeds known object field types");
            Check(get.Contains("ObjectFieldTypeCache.TryGetValue(property.name, out var knownType)", StringComparison.Ordinal)
                  && !get.Contains("switch (property.name)", StringComparison.Ordinal),
                "architecture guard: 164-15E-2: camera info editor avoids repeated switch and type lookups for known fields");
        }

        private static void VerifyRegistry()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            var project = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            Check(registry.Contains("\"--phase164-15\"", StringComparison.Ordinal), "architecture guard: 164-15F-1: validation registry exposes Phase164-15");
            Check(project.Contains("Phase164_15Validation.cs", StringComparison.Ordinal), "architecture guard: 164-15F-2: runtime validation project compiles Phase164-15");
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
