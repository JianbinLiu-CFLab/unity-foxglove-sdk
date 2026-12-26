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
            // 181A-7 and 181A-8 migrated to CustomRos2InterfaceAndDataTransportContractsTests.
        }

        private static void VerifyDiagnosticRanges(
            string diagnostics,
            string unshippedLedger,
            string shippedLedger,
            string r2fuDiagnostics,
            string r2fuUnshippedLedger)
        {
            // Positive FOXR2F008..013 literal and R2FU unshipped ledger checks migrated to FoxRunArtifactsScenesAndUnityAssetsContractsTests.
            // 181A-9 migrated to CustomRos2InterfaceAndDataTransportContractsTests.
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
            // 181B-1..4 and 181B-8 migrated to CustomRos2InterfaceAndDataTransportContractsTests.
            // 181B-6 (including coupled staticPackageJson name check) migrated to FoxRunArtifactsScenesAndUnityAssetsContractsTests.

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
            // 181D-5 migrated to CustomRos2InterfaceAndDataTransportContractsTests.
        }
    }
}
