// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-52 review closure for real-project and R2FU smoke validations.

using System;
using System.IO;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_52Validation
    {
        private static int _passed;

        public static void Validate()
        {
            _passed = 0;

            VerifyPhase127RuntimeRootAndCleanup();
            VerifyCameraInfoDistortionContract();
            VerifyR2fuTypedBindingThreadSafety();
            VerifyValidationRegistered();

            Console.WriteLine($"Phase 163-52: {_passed} real-project/R2FU smoke checks passed.");
        }

        private static void VerifyPhase127RuntimeRootAndCleanup()
        {
            var source = Read("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase127R2FURealProjectSmoke.cs");
            Check(source.Contains("dev.unity2foxglove.ros2forunity.runtime.", StringComparison.Ordinal)
                  && source.Contains("/runtime/ros2forunity", StringComparison.Ordinal)
                  && !source.Contains("ros2forunity.runtime.jazzy.win64/runtime/ros2forunity", StringComparison.Ordinal),
                "163-52A-1: Phase127 real-project smoke accepts any package R2FU runtime distro");
            Check(source.Contains("private bool _cleanedUp = true;", StringComparison.Ordinal)
                  && source.Contains("if (_cleanedUp)", StringComparison.Ordinal)
                  && source.Contains("WarnCleanupFailure(\"subscription\"", StringComparison.Ordinal),
                "163-52A-2: Phase127 cleanup is idempotent and logs teardown failures");
        }

        private static void VerifyCameraInfoDistortionContract()
        {
            var packageSource = Read("Packages/dev.unity2foxglove.ros2forunity/Samples~/ROS2 Standard Message Expansion/Phase132StandardCameraSource.cs");
            var importedSource = Read("Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/ROS2 Standard Message Expansion/Phase132StandardCameraSource.cs");

            Check(packageSource.Contains("D = new double[5]", StringComparison.Ordinal)
                  && importedSource.Contains("D = new double[5]", StringComparison.Ordinal)
                  && !packageSource.Contains("D = Array.Empty<double>()", StringComparison.Ordinal),
                "163-52C-1: Phase132 CameraInfo publishes five zero plumb_bob distortion coefficients");
        }

        private static void VerifyR2fuTypedBindingThreadSafety()
        {
            var binding = Read(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/FoxRunRos2CustomPublisherBinding.cs");
            var start = PhaseValidationSourceHelpers.SourceMethodWithPreprocessorSymbols(
                binding,
                "internal FoxRunRos2RegistrationResult TryStart", "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var callback = (MethodDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration(
                PhaseValidationSourceHelpers.SourceMethodWithPreprocessorSymbols(
                    binding, "private bool OnBusEnvelope", "UNITY2FOXGLOVE_ROS2_FOR_UNITY"));
            var publish = PhaseValidationSourceHelpers.SourceMethodWithPreprocessorSymbols(
                binding, "private bool PublishPayload", "UNITY2FOXGLOVE_ROS2_FOR_UNITY");

            Check(binding.Contains("Main-thread typed-bus binding", StringComparison.Ordinal)
                  && binding.Contains("only on the Unity main thread", StringComparison.Ordinal)
                  && binding.Contains("never participates in ROS executor callbacks", StringComparison.Ordinal),
                "163-52D-1: the typed R2FU publisher binding states its main-thread confinement explicitly");
            Check(start.Contains("_backend.Register<TEnvelope>(_contract, _qos)", StringComparison.Ordinal)
                  && start.Contains("_token = registration.Token;", StringComparison.Ordinal)
                  && SyntaxFactory.AreEquivalent(callback.ExpressionBody?.Expression,
                      SyntaxFactory.ParseExpression("PublishPayload(envelope.Payload, envelope.Origin, envelope.Sequence, envelope.TimestampNs)"))
                  && publish.Contains("Volatile.Read(ref _token)", StringComparison.Ordinal)
                  && publish.Contains("_backend.TryPublish(token, mapped)", StringComparison.Ordinal)
                  && !publish.Contains("_backend.Register", StringComparison.Ordinal),
                "163-52D-2: the typed R2FU hot path reuses its registered publisher token without registration work");
        }

        private static void VerifyValidationRegistered()
        {
            var project = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            Check(project.Contains("Phase163_52Validation.cs", StringComparison.Ordinal)
                  && registry.Contains("--phase163-52", StringComparison.Ordinal)
                  && registry.Contains("Phase163_52Validation.Validate", StringComparison.Ordinal),
                "163-52E-1: validation registry exposes --phase163-52");
        }

        private static string Read(string relativePath)
            => PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidDataException("[FAIL] " + label);
            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
