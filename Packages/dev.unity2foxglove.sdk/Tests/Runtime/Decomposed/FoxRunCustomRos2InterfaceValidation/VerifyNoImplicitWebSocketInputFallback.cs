// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Structural guard for the Phase181 custom ROS2 DTO interface boundary.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2ForUnity.Native;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Locks the ROS-free custom DTO model, the selected typesupport boundary,
    /// and the closed-generic Phase181 native transport seams.
    /// </summary>
    internal static partial class FoxRunCustomRos2InterfaceValidation
    {
        private static void VerifyNoImplicitWebSocketInputFallback(
            string validator,
            string emitter,
            string r2fuAnalyzerPipeline)
        {
            Check(!validator.Contains("CustomNativeBidirectionalContractDiagnosticId", StringComparison.Ordinal)
                  && !validator.Contains("NativeSubscribeDiagnosticId", StringComparison.Ordinal)
                  && !validator.Contains("NativeEncodingDiagnosticId", StringComparison.Ordinal)
                  && !validator.Contains("NativeSourcePublishDiagnosticId", StringComparison.Ordinal),
                "181A-7: neutral validation rejects WebSocket-only encoding on Provider-only routes without restoring legacy ROS diagnostics");

            Check(!emitter.Contains("Ros2InputDispatchEmitter", StringComparison.Ordinal),
                "181A-8: the R2FU analyzer owns selected Provider partials outside the core emitter");
        }

        private static void VerifyDiagnosticRanges(
            string diagnostics,
            string unshippedLedger,
            string shippedLedger,
            string r2fuDiagnostics,
            string r2fuUnshippedLedger)
        {
            var expectedIds = new[]
            {
                "FOXR2F008",
                "FOXR2F009",
                "FOXR2F010",
                "FOXR2F011",
                "FOXR2F012",
                "FOXR2F013",
            };
            Check(expectedIds.All(id =>
                      r2fuDiagnostics.Contains("\"" + id + "\"", StringComparison.Ordinal))
                  && expectedIds.All(id =>
                      r2fuUnshippedLedger.Contains(
                          id + " | FoxRun.R2FU |",
                          StringComparison.Ordinal))
                  && !r2fuUnshippedLedger.Contains("FOXRUN", StringComparison.Ordinal)
                  && !diagnostics.Contains("\"FOXRUN402\"", StringComparison.Ordinal)
                  && !diagnostics.Contains("\"FOXRUN606\"", StringComparison.Ordinal)
                  && !diagnostics.Contains("\"FOXRUN607\"", StringComparison.Ordinal)
                  && !diagnostics.Contains("\"FOXRUN608\"", StringComparison.Ordinal)
                  && !diagnostics.Contains("\"FOXRUN612\"", StringComparison.Ordinal)
                  && unshippedLedger.Contains(
                      "FOXRUN204, FOXRUN207-FOXRUN212, FOXRUN402, FOXRUN606-FOXRUN608, and FOXRUN611-FOXRUN615 are retired before release with the removed closed transport model and remain permanently reserved.",
                      StringComparison.Ordinal)
                  && !diagnostics.Contains("\"FOXRUN205\"", StringComparison.Ordinal)
                  && !diagnostics.Contains("\"FOXRUN206\"", StringComparison.Ordinal)
                  && !diagnostics.Contains("\"FOXRUN214\"", StringComparison.Ordinal)
                  && unshippedLedger.Contains("FOXRUN205 | FoxRun | Error | Retired before release;", StringComparison.Ordinal)
                  && unshippedLedger.Contains("FOXRUN206 | FoxRun | Error | Retired before release;", StringComparison.Ordinal)
                  && unshippedLedger.Contains("FOXRUN214 | FoxRun | Error | Retired before release;", StringComparison.Ordinal)
                  && !diagnostics.Contains("\"FOXRUN036\"", StringComparison.Ordinal)
                  && shippedLedger.Contains("FOXRUN036 | FoxRun |", StringComparison.Ordinal)
                  && unshippedLedger.Contains("FOXRUN036 | FoxRun | Error | Retired;", StringComparison.Ordinal),
                "181A-9: R2FU owns active custom/directional diagnostics while legacy core IDs and FOXRUN036 stay reserved");
        }

        private static void VerifyStaticSourcePackageBoundary(
            string interfaceIdentity,
            string interfaceRenderer,
            string interfaceWriter,
            string interfacePreflight,
            string sourceGeneratorProject,
            string staticPackageJson,
            string staticLock,
            string staticCmake,
            string descriptorWriter)
        {
            Check(!interfaceIdentity.Contains("ROS2.", StringComparison.Ordinal),
                "181B-1: one ROS-free static interface identity freezes a chosen package stem across explicit revisions");

            Check(!interfaceRenderer.Contains("Typesupport", StringComparison.Ordinal),
                "181B-2: renderer keeps generated ROS interface sources independent of typesupport");

            Check(!interfaceWriter.Contains("ROS2.", StringComparison.Ordinal),
                "181B-3: writer stages outside Packages and preserves the prior source package on cancellation or failure");

            Check(!interfacePreflight.Contains("using ROS2", StringComparison.Ordinal)
                  && !interfacePreflight.Contains("DllImport", StringComparison.Ordinal)
                  && !interfacePreflight.Contains("Assembly.Load", StringComparison.Ordinal)
                  && !interfacePreflight.Contains("Ros2ForUnityRuntimeSelection", StringComparison.Ordinal)
                  && !interfacePreflight.Contains("RMW_IMPLEMENTATION", StringComparison.Ordinal),
                "181B-4: R2FU source preflight remains independent of RMW selection and native loading");

            var staticRosPackageName = ReadRequiredJsonString(staticLock, "rosPackageName");
            Check(staticPackageJson.Contains("\"name\": \"dev.unity2foxglove.foxrun.ros2.interfaces\"", StringComparison.Ordinal)
                  && staticLock.Contains("\"lockSchemaVersion\":1", StringComparison.Ordinal)
                  && staticLock.Contains("\"interfaceDigest\":\"", StringComparison.Ordinal)
                  && staticCmake.Contains("project(" + staticRosPackageName + ")", StringComparison.Ordinal)
                  && staticCmake.Contains("rosidl_generate_interfaces", StringComparison.Ordinal),
                "181B-6: tracked static UPM package CMake identity follows the lock-selected portable ROS package revision");

            Check(!sourceGeneratorProject.Contains("FoxRunRos2InterfaceDigest.cs", StringComparison.Ordinal)
                  && !sourceGeneratorProject.Contains("FoxRunRos2InterfaceLock.cs", StringComparison.Ordinal)
                  && !sourceGeneratorProject.Contains("FoxRunRos2InterfaceJsonWriter.cs", StringComparison.Ordinal)
                  && !descriptorWriter.Contains("using Unity.FoxgloveSDK.Components;", StringComparison.Ordinal),
                "181B-8: static-package editor helpers stay out of the analyzer compile surface");

            var mapperDirectory = Path.Combine(
                PhaseValidationSourceHelpers.FindRequiredRepoRoot(),
                "Packages",
                "dev.unity2foxglove.ros2forunity",
                "Editor",
                "Native",
                "FoxRun",
                "Decomposed",
                "Ros2CustomDtoMapperEmitter");
            var projectDirectory = Path.GetDirectoryName(
                Path.Combine(
                    PhaseValidationSourceHelpers.FindRequiredRepoRoot(),
                    "Packages",
                    "dev.unity2foxglove.ros2forunity",
                    "Editor",
                    "SourceGenerators",
                    "FoxRunR2fuSourceGenerator.csproj"));
            var mapperRoot = Path.GetFullPath(mapperDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var actualMapperFiles = Directory.GetFiles(mapperDirectory, "*.cs", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(mapperDirectory, path).Replace('\\', '/'))
                .ToHashSet(StringComparer.Ordinal);
            var compileMapperFiles = XDocument.Parse(sourceGeneratorProject)
                .Descendants()
                .Where(element => element.Name.LocalName == "Compile")
                .SelectMany(element => (element.Attribute("Include")?.Value ?? string.Empty)
                    .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Select(value => Path.GetFullPath(Path.Combine(
                    projectDirectory!,
                    value.Replace('\\', Path.DirectorySeparatorChar))))
                .Where(path => path.StartsWith(mapperRoot, StringComparison.OrdinalIgnoreCase))
                .Select(path => Path.GetRelativePath(mapperDirectory, path).Replace('\\', '/'))
                .ToHashSet(StringComparer.Ordinal);
            var expectedMapperFiles = new HashSet<string>(
                new[]
                {
                    "Ros2CustomDtoMapperEmitter.Mapping.cs",
                    "Ros2CustomDtoMapperEmitter.RosPayload.cs",
                    "Ros2CustomDtoMapperEmitter.Equality.cs",
                    "Ros2CustomDtoMapperEmitter.Utilities.cs",
                },
                StringComparer.Ordinal);
            Check(expectedMapperFiles.SetEquals(actualMapperFiles)
                  && expectedMapperFiles.SetEquals(compileMapperFiles),
                "181B-9: R2FU source-generator Compile entries exactly cover the canonical mapper source set");
        }

        private static void VerifyRegistryEntry()
        {
            var entries = PhaseValidationRegistry.All
                .Where(entry => string.Equals(entry.Flag, "--phase181", StringComparison.Ordinal))
                .ToArray();
            var handlerEntries = PhaseValidationRegistry.All
                .Where(entry => entry.Run == (Action)Validate)
                .ToArray();
            var defaultEntries = PhaseValidationRegistry.DefaultValidations(includeLocalEvidence: false)
                .Where(entry => string.Equals(entry.Flag, "--phase181", StringComparison.Ordinal))
                .ToArray();

            Check(entries.Length == 1
                  && handlerEntries.Length == 1
                  && ReferenceEquals(entries[0], handlerEntries[0])
                  && entries[0].Category == ValidationCategory.CiSafe
                  && entries[0].IncludeInDefault
                  && entries[0].Evidence == (ValidationEvidence.Behavior | ValidationEvidence.Structural)
                  && defaultEntries.Length == 1
                  && string.Equals(entries[0].Name, "FoxRun custom R2FU interface interop release gate", StringComparison.Ordinal),
                "181F-9: Phase181 updates its one registry entry to the default behavior and structural release gate");
        }

        private static void VerifyTypesupportAddOnActivation(
            string transaction,
            string runtimeSelection,
            string defineInstaller,
            string playModeGuard)
        {
            Check(transaction.Contains("EvaluateActive", StringComparison.Ordinal)
                  && transaction.Contains("WriteAtomically", StringComparison.Ordinal)
                  && transaction.Contains("File.Replace", StringComparison.Ordinal)
                  && transaction.Contains("Client.Resolve", StringComparison.Ordinal) == false
                  && transaction.Contains("property.Name == StaticInterfacePackageId", StringComparison.Ordinal)
                  // The transaction documents Unity ownership of the lock;
                  // reject an actual packages-lock.json write path instead of
                  // treating that explanatory text as a violation.
                  && transaction.Contains("packages-lock.json", StringComparison.Ordinal) == false
                  && transaction.Contains("NativePluginRelativeDirectory", StringComparison.Ordinal),
                "181C-1: add-on transaction validates manifest-owned candidates and never writes Unity lock state");

        }

        private static void VerifyTypedNativeTransport(string customOutboundPolicy)
        {
            Check(!customOutboundPolicy.Contains("foxRunRos2NativeCopyBudget", StringComparison.Ordinal),
                "181D-5: outbound mapping is independent of the inbound copy budget and retains timestamp and disposal wiring");
        }
    }
}
