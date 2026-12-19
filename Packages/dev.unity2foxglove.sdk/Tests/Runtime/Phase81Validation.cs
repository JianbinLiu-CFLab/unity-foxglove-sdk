// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 81 validation for OpenH264 official-binary camera integration.

using System;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validates Phase 81 through source checks and Unity-free conversion tests.
    /// The test assembly intentionally avoids requiring an OpenH264 DLL or helper
    /// executable at test time.
    /// </summary>
    public static class Phase81Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 81: OpenH264 Official Binary Camera Integration ===");
            _passed = 0;

            VerifyCameraModeProfile();
            VerifyRuntimeRoutingSources();
            VerifyInspectorUxSources();
            VerifyInstallerSources();
            VerifyNativeHelperSource();
            VerifyNoBundledOpenH264Binaries();
            VerifyRgb24ToI420Converter();
            VerifyOpenH264OptionsValidation();

            Console.WriteLine($"Phase 81: {_passed} checks passed.");
        }

        private static void VerifyCameraModeProfile()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraOutputMode.cs");
        }

        private static void VerifyRuntimeRoutingSources()
        {
            // 81B-1, 81B-2, and 81B-4 publisher wiring are covered by CameraPublisherVideoAndSensorContractTests.CameraPublisherOutputModeAndVideoFieldContracts.
            var videoPipeline = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraVideoPublishPipeline.cs");
            var factory = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/CameraVideoSidecarOptionsFactory.cs");
            var session = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/CameraVideoSidecarSession.cs");

            var iface = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/ICameraVideoEncoderSidecar.cs");

            var ffmpegIface = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/IFfmpegVideoEncoderSidecar.cs");

            var h264Sidecar = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/FfmpegH264EncoderSidecar.cs");
            var h265Sidecar = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Video/FfmpegH265EncoderSidecar.cs");
        }

        private static void VerifyInspectorUxSources()
        {
            var editor = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            var profile = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/CameraOutputMode.cs");
            Check(!editor.Contains("GUILayout.Button(\"Browse\")"),
                "81C-4: OpenH264 section avoids full-width Browse buttons");
        }

        private static void VerifyInstallerSources()
        {
            var manifest = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264OfficialBinaryManifest.cs");
            Check(!manifest.Contains("latest"),
                "81D-2: installer manifest does not use latest");

            var installer = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264OfficialBinaryInstaller.cs");
            Check(!installer.Contains("SetEnvironmentVariable"),
                "81D-6: installer does not mutate PATH");
            Check(!installer.Contains("Program Files"),
                "81D-7: installer does not target Program Files");

            var checker = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264ExecutableCheck.cs");

            var location = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Publishers/OpenH264InstallLocation.cs");

            var notices = ReadRepoText("THIRD_PARTY_NOTICES.md");
            Check(notices.Contains("OpenH264 headers") && notices.Contains("BSD-2-Clause"),
                "81D-18: third-party notices document vendored OpenH264 headers");
        }

        private static void VerifyNativeHelperSource()
        {
            var helper = ReadRepoText("Scripts/native/openh264_probe/openh264_probe_encoder.cpp");

            var packageHelper = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Native/OpenH264/openh264_probe_encoder.cpp");

            var packageHeader = ReadRepoText("Packages/dev.unity2foxglove.sdk/Editor/Native/OpenH264/v2.6.0/include/wels/codec_api.h");
        }

        private static void VerifyNoBundledOpenH264Binaries()
        {
            Check(!OpenH264ValidationHelpers.HasCommittedOpenH264BinaryArtifacts(),
                "81F-1: no OpenH264 binary artifacts are committed under package/assets paths");

            var packageJson = ReadRepoText("Packages/dev.unity2foxglove.sdk/package.json");
            Check(!ContainsAny(packageJson, "openh264", "OpenH264"),
                "81F-2: SDK package.json has no OpenH264 dependency");
        }

        private static void VerifyRgb24ToI420Converter()
        {
            var converter = FindType("Foxglove.Schemas.Video.Rgb24ToI420Converter");
            Check(converter != null, "81G-1: RGB24-to-I420 converter type exists");

            var method = converter.GetMethod(
                "TryConvertRgb24ToI420",
                BindingFlags.Public | BindingFlags.Static,
                null,
                new[] { typeof(byte[]), typeof(int), typeof(int), typeof(byte[]), typeof(bool), typeof(string).MakeByRefType() },
                null);
            Check(method != null, "81G-2: converter exposes tested TryConvertRgb24ToI420 API");

            var rgb = new byte[]
            {
                255, 0, 0,   0, 255, 0,
                0, 0, 255,   255, 255, 255
            };
            var i420 = new byte[6];
            var args = new object[] { rgb, 2, 2, i420, false, "" };
            Check((bool)method.Invoke(null, args), "81G-3: converter accepts a valid 2x2 RGB24 frame");
            Check(i420.Length == 6, "81G-4: 2x2 I420 output has 6 bytes");
            Check(i420[0] == ComputeY(255, 0, 0)
                  && i420[1] == ComputeY(0, 255, 0)
                  && i420[2] == ComputeY(0, 0, 255)
                  && i420[3] == ComputeY(255, 255, 255),
                "81G-5: converter preserves row order when flipVertical=false");
            Check(i420[4] == ComputeU(127, 127, 127)
                  && i420[5] == ComputeV(127, 127, 127),
                "81G-5b: converter writes averaged U and V chroma planes");

            var flipped = new byte[6];
            args = new object[] { rgb, 2, 2, flipped, true, "" };
            Check((bool)method.Invoke(null, args), "81G-6: converter accepts flipVertical=true");
            Check(flipped[0] == ComputeY(0, 0, 255)
                  && flipped[1] == ComputeY(255, 255, 255)
                  && flipped[2] == ComputeY(255, 0, 0)
                  && flipped[3] == ComputeY(0, 255, 0),
                "81G-7: converter vertically flips source rows when requested");

            args = new object[] { new byte[3 * 3 * 2], 3, 2, new byte[9], false, "" };
            Check(!(bool)method.Invoke(null, args) && ErrorContains(args, 5, "even"),
                "81G-8: converter rejects odd width with clear error");

            args = new object[] { new byte[2 * 3 * 3], 2, 3, new byte[9], false, "" };
            Check(!(bool)method.Invoke(null, args) && ErrorContains(args, 5, "even"),
                "81G-9: converter rejects odd height with clear error");

            args = new object[] { new byte[1], 2, 2, new byte[6], false, "" };
            Check(!(bool)method.Invoke(null, args) && ErrorContains(args, 5, "RGB24"),
                "81G-10: converter rejects short RGB24 buffers");

            args = new object[] { rgb, 2, 2, new byte[5], false, "" };
            Check(!(bool)method.Invoke(null, args) && ErrorContains(args, 5, "I420"),
                "81G-11: converter rejects short I420 buffers");
        }

        private static void VerifyOpenH264OptionsValidation()
        {
            var optionsType = FindType("Foxglove.Schemas.Video.OpenH264EncoderOptions");
            Check(optionsType != null, "81H-1: OpenH264 encoder options type exists");

            var tempDir = Path.Combine(Path.GetTempPath(), "unity2foxglove_phase81_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var helper = Path.Combine(tempDir, "openh264_probe_encoder.exe");
                var compressed = Path.Combine(tempDir, "openh264-2.6.0-win64.dll.bz2");
                File.WriteAllBytes(helper, new byte[] { 0 });
                File.WriteAllBytes(compressed, new byte[] { 0 });

                var options = Activator.CreateInstance(optionsType);
                optionsType.GetField("HelperExecutablePath").SetValue(options, helper);
                optionsType.GetField("OpenH264DllPath").SetValue(options, compressed);
                optionsType.GetField("Width").SetValue(options, 16);
                optionsType.GetField("Height").SetValue(options, 16);
                optionsType.GetField("FrameRate").SetValue(options, 1);
                optionsType.GetField("BitrateKbps").SetValue(options, 64);
                optionsType.GetField("KeyframeInterval").SetValue(options, 1);

                var args = new object[] { "" };
                var validate = optionsType.GetMethod("Validate", new[] { typeof(string).MakeByRefType() });
                Check(validate != null, "81H-2: OpenH264 options expose Validate(out error)");
                Check(!(bool)validate.Invoke(options, args) && ((string)args[0]).Contains(".bz2"),
                    "81H-3: OpenH264 options reject compressed bz2 downloads as DLL paths");
            }
            finally
            {
                try
                {
                    Directory.Delete(tempDir, recursive: true);
                }
                catch
                {
                }
            }
        }

        private static byte ComputeY(int r, int g, int b)
            => ClampToByte(((66 * r + 129 * g + 25 * b + 128) >> 8) + 16);

        private static byte ComputeU(int r, int g, int b)
            => ClampToByte(((-38 * r - 74 * g + 112 * b + 128) >> 8) + 128);

        private static byte ComputeV(int r, int g, int b)
            => ClampToByte(((112 * r - 94 * g - 18 * b + 128) >> 8) + 128);

        private static byte ClampToByte(int value)
        {
            if (value < 0) return 0;
            if (value > 255) return 255;
            return (byte)value;
        }

        private static bool ErrorContains(object[] args, int index, string needle)
            => args != null
               && index >= 0
               && index < args.Length
               && args[index] is string error
               && error.Contains(needle);

        private static bool ContainsAll(string text, params string[] needles)
            => needles.All(needle => text.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0);

        private static bool ContainsAny(string text, params string[] needles)
        {
            if (string.IsNullOrEmpty(text))
                return false;

            return needles.Any(needle =>
                text.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static void Check(bool condition, string name)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + name);

            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = FindRepoRoot();
            if (root == null)
                throw new DirectoryNotFoundException("Could not find repository root.");

            var full = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full))
                throw new FileNotFoundException("Required validation fixture is missing: " + relativePath, full);

            return PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);
        }

        private static string FindRepoRoot()
            => Phase16Validation.FindRepoRoot();

        private static Type FindType(string fullName)
            => PhaseValidationReflectionHelpers.FindType(fullName);
    }
}
