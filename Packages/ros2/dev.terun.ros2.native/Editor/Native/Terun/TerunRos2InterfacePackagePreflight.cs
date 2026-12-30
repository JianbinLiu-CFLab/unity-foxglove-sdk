// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Terun
// Purpose: ROS-free source-package preflight for the Phase181 static interface package.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2ForUnity.Native;

namespace Unity.FoxgloveSDK.Editor
{
    /// <summary>
    /// Source-package state only. This enum intentionally does not share or
    /// translate to the later Player-safe typesupport add-on readiness enum.
    /// The similarly named states describe different ownership boundaries.
    /// </summary>
    public enum TerunRos2InterfaceSourcePreflightState
    {
        NotRequired = 0,
        ReadyForBuild = 1,
        MissingSource = 2,
        StaleSource = 3,
        InvalidSource = 4,
        RevisionRequired = 5
    }

    public enum TerunRos2InterfaceSourcePreflightDiagnosticCode
    {
        None = 0,
        NoCustomContracts = 1,
        SourcePackageMissing = 2,
        SourceLockMissing = 3,
        SourceLockInvalid = 4,
        SourceFileMissing = 5,
        SourceFileChanged = 6,
        SourceMessageUnexpected = 7,
        LockedSchemaChanged = 8,
        InvalidCustomContract = 9
    }

    public sealed class TerunRos2InterfaceSourcePreflightContract
    {
        internal TerunRos2InterfaceSourcePreflightContract(
            string declaringType,
            string memberName,
            string dtoIdentity,
            string payloadMessageName,
            string envelopeMessageName)
        {
            DeclaringType = declaringType ?? string.Empty;
            MemberName = memberName ?? string.Empty;
            DtoIdentity = dtoIdentity ?? string.Empty;
            PayloadMessageName = payloadMessageName ?? string.Empty;
            EnvelopeMessageName = envelopeMessageName ?? string.Empty;
        }

        public string DeclaringType { get; }
        public string MemberName { get; }
        public string DtoIdentity { get; }
        public string PayloadMessageName { get; }
        public string EnvelopeMessageName { get; }
    }

    public sealed class TerunRos2InterfaceSourcePreflightResult
    {
        internal TerunRos2InterfaceSourcePreflightResult(
            TerunRos2InterfaceSourcePreflightState state,
            TerunRos2InterfaceSourcePreflightDiagnosticCode diagnosticCode,
            string rosPackageName,
            string interfaceDigest,
            string action,
            IReadOnlyList<TerunRos2InterfaceSourcePreflightContract> contracts)
        {
            State = state;
            DiagnosticCode = diagnosticCode;
            RosPackageName = rosPackageName ?? string.Empty;
            InterfaceDigest = interfaceDigest ?? string.Empty;
            ShortDigest = InterfaceDigest.Length >= 12 ? InterfaceDigest.Substring(0, 12) : InterfaceDigest;
            Action = action ?? string.Empty;
            Contracts = (contracts ?? Array.Empty<TerunRos2InterfaceSourcePreflightContract>()).ToArray();
        }

        public TerunRos2InterfaceSourcePreflightState State { get; }
        public TerunRos2InterfaceSourcePreflightDiagnosticCode DiagnosticCode { get; }
        public string RosPackageName { get; }
        public string InterfaceDigest { get; }
        public string ShortDigest { get; }
        public string Action { get; }
        public IReadOnlyList<TerunRos2InterfaceSourcePreflightContract> Contracts { get; }
        public bool IsReady => State == TerunRos2InterfaceSourcePreflightState.NotRequired
                               || State == TerunRos2InterfaceSourcePreflightState.ReadyForBuild;
    }

    /// <summary>
    /// Checks the tracked, source-only UPM interface package. It never loads a
    /// native DLL, queries RMW capabilities, or inspects a typesupport add-on.
    /// </summary>
    public static class TerunRos2InterfacePackagePreflight
    {
        private const string LockRelativePath = "RuntimeSupport/terun-ros2-interface-lock.json";

        public static TerunRos2InterfaceSourcePreflightResult Evaluate(
            string packageRoot,
            TerunGenerationModel model,
            bool sampleMetadata = false)
        {
            if (string.IsNullOrWhiteSpace(packageRoot))
                throw new ArgumentException("The static interface package root is required.", nameof(packageRoot));
            if (model == null)
                throw new ArgumentNullException(nameof(model));

            TerunRos2InterfaceRenderedPackage requested;
            try
            {
                requested = TerunRos2InterfacePackageRenderer.Render(model, sampleMetadata: sampleMetadata);
            }
            catch (TerunRos2InterfaceRenderException)
            {
                return Result(
                    TerunRos2InterfaceSourcePreflightState.InvalidSource,
                    TerunRos2InterfaceSourcePreflightDiagnosticCode.InvalidCustomContract,
                    string.Empty,
                    string.Empty,
                    "Fix the custom DTO contract before generating the static ROS2 interface package.",
                    Array.Empty<TerunRos2InterfaceSourcePreflightContract>());
            }

            if (!requested.HasCustomContracts)
            {
                return Result(
                    TerunRos2InterfaceSourcePreflightState.NotRequired,
                    TerunRos2InterfaceSourcePreflightDiagnosticCode.NoCustomContracts,
                    string.Empty,
                    string.Empty,
                    "No custom Terun ROS2 DTO contracts require a source package.",
                    Array.Empty<TerunRos2InterfaceSourcePreflightContract>());
            }

            var requestedContracts = Contracts(requested.Lock);
            if (!Directory.Exists(packageRoot))
            {
                return Result(
                    TerunRos2InterfaceSourcePreflightState.MissingSource,
                    TerunRos2InterfaceSourcePreflightDiagnosticCode.SourcePackageMissing,
                    requested.Lock.RosPackageName,
                    requested.InterfaceDigest,
                    "Generate the initial locked static ROS2 interface package.",
                    requestedContracts);
            }

            var lockPath = GetPath(packageRoot, LockRelativePath);
            if (!File.Exists(lockPath))
            {
                return Result(
                    TerunRos2InterfaceSourcePreflightState.InvalidSource,
                    TerunRos2InterfaceSourcePreflightDiagnosticCode.SourceLockMissing,
                    requested.Lock.RosPackageName,
                    requested.InterfaceDigest,
                    "Restore or explicitly generate a valid source-package lock before building typesupport.",
                    requestedContracts);
            }

            TerunRos2InterfaceLock currentLock;
            try
            {
                currentLock = TerunRos2InterfaceLock.Parse(File.ReadAllText(lockPath));
            }
            catch (Exception exception) when (exception is FormatException || exception is IOException || exception is UnauthorizedAccessException)
            {
                return Result(
                    TerunRos2InterfaceSourcePreflightState.InvalidSource,
                    TerunRos2InterfaceSourcePreflightDiagnosticCode.SourceLockInvalid,
                    requested.Lock.RosPackageName,
                    requested.InterfaceDigest,
                    "Restore a deterministic lock; this source package must not be rebuilt from an invalid lock.",
                    requestedContracts);
            }

            TerunRos2InterfaceRenderedPackage current;
            try
            {
                current = TerunRos2InterfacePackageRenderer.Render(
                    model,
                    currentLock.RosPackageName,
                    sampleMetadata);
            }
            catch (TerunRos2InterfaceRenderException)
            {
                return Result(
                    TerunRos2InterfaceSourcePreflightState.InvalidSource,
                    TerunRos2InterfaceSourcePreflightDiagnosticCode.InvalidCustomContract,
                    currentLock.RosPackageName,
                    currentLock.InterfaceDigest,
                    "Fix the custom DTO contract before evaluating the existing source package.",
                    Contracts(currentLock));
            }

            if (!string.Equals(currentLock.InterfaceDigest, current.InterfaceDigest, StringComparison.Ordinal))
            {
                return Result(
                    TerunRos2InterfaceSourcePreflightState.RevisionRequired,
                    TerunRos2InterfaceSourcePreflightDiagnosticCode.LockedSchemaChanged,
                    currentLock.RosPackageName,
                    current.InterfaceDigest,
                    TerunRos2InterfacePackageWriter.LockedSchemaAction,
                    Contracts(current.Lock));
            }

            var lockIntegrity = ValidateRecordedMessageDigests(packageRoot, currentLock);
            if (lockIntegrity != TerunRos2InterfaceSourcePreflightDiagnosticCode.None)
            {
                return Result(
                    lockIntegrity == TerunRos2InterfaceSourcePreflightDiagnosticCode.SourceFileMissing
                        ? TerunRos2InterfaceSourcePreflightState.StaleSource
                        : TerunRos2InterfaceSourcePreflightState.InvalidSource,
                    lockIntegrity,
                    currentLock.RosPackageName,
                    currentLock.InterfaceDigest,
                    "Restore the locked generated messages and their recorded digest before building typesupport.",
                    Contracts(currentLock));
            }

            var stale = FindStaleGeneratedPath(packageRoot, current);
            if (stale != null)
            {
                return Result(
                    TerunRos2InterfaceSourcePreflightState.StaleSource,
                    stale.Value.Code,
                    currentLock.RosPackageName,
                    currentLock.InterfaceDigest,
                    "Regenerate only after confirming the existing lock still represents the intended wire schema.",
                    Contracts(currentLock));
            }

            return Result(
                TerunRos2InterfaceSourcePreflightState.ReadyForBuild,
                TerunRos2InterfaceSourcePreflightDiagnosticCode.None,
                currentLock.RosPackageName,
                currentLock.InterfaceDigest,
                "Source package is locked and ready for the separate typesupport build step.",
                Contracts(currentLock));
        }

        private static TerunRos2InterfaceSourcePreflightDiagnosticCode ValidateRecordedMessageDigests(
            string packageRoot,
            TerunRos2InterfaceLock @lock)
        {
            foreach (var contract in @lock.Contracts)
            {
                if (!string.Equals(
                        contract.EnvelopeMessageName,
                        TerunRos2InterfaceIdentity.BuildEnvelopeMessageName(contract.PayloadMessageName),
                        StringComparison.Ordinal))
                {
                    return TerunRos2InterfaceSourcePreflightDiagnosticCode.SourceLockInvalid;
                }

                var payloadPath = GetPath(packageRoot, "Ros2Package~/msg/" + contract.PayloadMessageName + ".msg");
                var envelopePath = GetPath(packageRoot, "Ros2Package~/msg/" + contract.EnvelopeMessageName + ".msg");
                if (!File.Exists(payloadPath) || !File.Exists(envelopePath))
                    return TerunRos2InterfaceSourcePreflightDiagnosticCode.SourceFileMissing;

                byte[] payloadBytes;
                byte[] envelopeBytes;
                try
                {
                    payloadBytes = File.ReadAllBytes(payloadPath);
                    envelopeBytes = File.ReadAllBytes(envelopePath);
                }
                catch (Exception exception) when (
                    exception is IOException
                    || exception is UnauthorizedAccessException)
                {
                    return TerunRos2InterfaceSourcePreflightDiagnosticCode.SourceLockInvalid;
                }

                var payloadDigest = TerunRos2InterfaceDigest.Compute(
                    TerunRos2InterfaceIdentity.InterfaceSchemaVersion,
                    new[] { new TerunRos2InterfaceDigestInput("Ros2Package~/msg/" + contract.PayloadMessageName + ".msg", payloadBytes) });
                var envelopeDigest = TerunRos2InterfaceDigest.Compute(
                    TerunRos2InterfaceIdentity.InterfaceSchemaVersion,
                    new[] { new TerunRos2InterfaceDigestInput("Ros2Package~/msg/" + contract.EnvelopeMessageName + ".msg", envelopeBytes) });
                if (!string.Equals(payloadDigest, contract.MessageDigest, StringComparison.Ordinal)
                    || !string.Equals(envelopeDigest, contract.EnvelopeDigest, StringComparison.Ordinal))
                {
                    return TerunRos2InterfaceSourcePreflightDiagnosticCode.SourceLockInvalid;
                }
            }

            return TerunRos2InterfaceSourcePreflightDiagnosticCode.None;
        }

        private static StalePath? FindStaleGeneratedPath(
            string packageRoot,
            TerunRos2InterfaceRenderedPackage expected)
        {
            foreach (var file in expected.Files)
            {
                // The lock records the provenance that created the static wire
                // package. New contracts may reuse an already locked DTO shape,
                // which leaves every wire artifact and the interface digest
                // unchanged while legitimately adding authoring-only metadata.
                // ValidateRecordedMessageDigests above verifies the persisted
                // lock against the generated message files; do not compare it
                // to the current authoring model here.
                if (string.Equals(file.RelativePath, LockRelativePath, StringComparison.Ordinal))
                    continue;

                var path = GetPath(packageRoot, file.RelativePath);
                if (!File.Exists(path))
                    return new StalePath(TerunRos2InterfaceSourcePreflightDiagnosticCode.SourceFileMissing);
                if (!File.ReadAllBytes(path).SequenceEqual(file.Bytes))
                    return new StalePath(TerunRos2InterfaceSourcePreflightDiagnosticCode.SourceFileChanged);
            }

            var expectedMessages = new HashSet<string>(
                expected.Files
                    .Where(file => file.RelativePath.StartsWith("Ros2Package~/msg/", StringComparison.Ordinal)
                                   && file.RelativePath.EndsWith(".msg", StringComparison.Ordinal))
                    .Select(file => file.RelativePath),
                StringComparer.Ordinal);
            var messageDirectory = Path.Combine(packageRoot, "Ros2Package~", "msg");
            if (Directory.Exists(messageDirectory))
            {
                foreach (var actualPath in Directory.GetFiles(messageDirectory, "*.msg", SearchOption.TopDirectoryOnly))
                {
                    var relativePath = "Ros2Package~/msg/" + Path.GetFileName(actualPath);
                    if (!expectedMessages.Contains(relativePath))
                        return new StalePath(TerunRos2InterfaceSourcePreflightDiagnosticCode.SourceMessageUnexpected);
                }
            }

            return null;
        }

        private static IReadOnlyList<TerunRos2InterfaceSourcePreflightContract> Contracts(TerunRos2InterfaceLock @lock)
            => (@lock?.Contracts ?? Array.Empty<TerunRos2InterfaceContractLock>())
                .Select(contract => new TerunRos2InterfaceSourcePreflightContract(
                    contract.DeclaringType,
                    contract.MemberName,
                    contract.DtoIdentity,
                    contract.PayloadMessageName,
                    contract.EnvelopeMessageName))
                .ToArray();

        private static TerunRos2InterfaceSourcePreflightResult Result(
            TerunRos2InterfaceSourcePreflightState state,
            TerunRos2InterfaceSourcePreflightDiagnosticCode diagnosticCode,
            string rosPackageName,
            string interfaceDigest,
            string action,
            IReadOnlyList<TerunRos2InterfaceSourcePreflightContract> contracts)
            => new TerunRos2InterfaceSourcePreflightResult(
                state,
                diagnosticCode,
                rosPackageName,
                interfaceDigest,
                action,
                contracts);

        private static string GetPath(string root, string relativePath)
            => Path.Combine(root, TerunRos2InterfaceDigest.NormalizeRelativePath(relativePath).Replace('/', Path.DirectorySeparatorChar));

        private readonly struct StalePath
        {
            public StalePath(TerunRos2InterfaceSourcePreflightDiagnosticCode code)
            {
                Code = code;
            }

            public TerunRos2InterfaceSourcePreflightDiagnosticCode Code { get; }
        }
    }
}
