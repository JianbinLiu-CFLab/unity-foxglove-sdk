// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/FoxRun
// Purpose: Scans loaded assemblies for FoxRun members and FoxService methods.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Unity.FoxgloveSDK.Components;
using UnityEngine;

namespace Unity.FoxgloveSDK.Editor
{
    public static partial class FoxrunCodeGenerator
    {
        private static string _scanAssemblyFingerprint;
        private static FoxRunScanResult _cachedFoxRunScan;
        private static string _reflectionModelFingerprint;
        private static FoxRunGenerationModel _cachedReflectionGenerationModel;

        internal static void InvalidateReflectionDiscoveryCache()
        {
            _scanAssemblyFingerprint = null;
            _cachedFoxRunScan = null;
            _reflectionModelFingerprint = null;
            _cachedReflectionGenerationModel = null;
        }

        private static FoxRunAndServiceScanResult ScanFoxRunMembersAndServices(bool ignoreReflectionTypeLoadExceptions)
        {
            var byClass = new Dictionary<(string Ns, string ClassName), List<MemberData>>();
            var manifestMembers = new List<FoxRunManifestMember>();
            var reflectionMembers = new List<FoxRunReflectionGenerationMember>();
            var serviceEntries = new List<FoxServiceScanEntry>();
            var foxRunTypes = new List<(string AsmName, string Ns, string ClassName)>();

            var complete = true;
            VisitLoadedFoxRunComponentTypes(ignoreReflectionTypeLoadExceptions, (asm, type) =>
            {
                var ns = type.Namespace ?? "";
                var key = (ns, type.Name);

                var members = ScanType(type);
                var methods = ScanServiceType(type);
                if ((members.Count > 0 || methods.Count > 0)
                    && !TryValidatePhysicalHostIdentity(
                        type,
                        ignoreReflectionTypeLoadExceptions))
                {
                    // A malformed host is isolated to this type during an
                    // Editor refresh. Build-time scans pass false and still
                    // fail closed by propagating the validation exception.
                    return;
                }

                if (members.Count > 0)
                {
                    foxRunTypes.Add((asm.GetName().Name, ns, type.Name));
                    AddFoxRunMembers(key, members, byClass, manifestMembers, reflectionMembers);
                }

                if (methods.Count > 0)
                {
                    var owner = string.IsNullOrEmpty(ns) ? type.Name : ns + "." + type.Name;
                    foreach (var method in methods)
                        serviceEntries.Add(new FoxServiceScanEntry(key, owner, method));
                }
            }, out complete);

            return new FoxRunAndServiceScanResult(
                new FoxRunScanResult(byClass, manifestMembers, reflectionMembers, complete),
                BuildFoxServiceScanResult(serviceEntries),
                foxRunTypes);
        }

        private static FoxRunScanResult ScanFoxRunMembers(bool ignoreReflectionTypeLoadExceptions)
        {
            var fingerprint = GetLoadedAssemblyFingerprint();
            if (ignoreReflectionTypeLoadExceptions
                && _cachedFoxRunScan != null
                && string.Equals(_scanAssemblyFingerprint, fingerprint, StringComparison.Ordinal))
                return _cachedFoxRunScan;

            var byClass = new Dictionary<(string Ns, string ClassName), List<MemberData>>();
            var manifestMembers = new List<FoxRunManifestMember>();
            var reflectionMembers = new List<FoxRunReflectionGenerationMember>();
            var complete = true;

            VisitLoadedFoxRunComponentTypes(ignoreReflectionTypeLoadExceptions, (asm, type) =>
            {
                var ns = type.Namespace ?? "";
                var members = ScanType(type);
                if (members.Count > 0
                    && !TryValidatePhysicalHostIdentity(
                        type,
                        ignoreReflectionTypeLoadExceptions))
                {
                    // Keep a single unsupported host from cancelling the
                    // entire best-effort manifest refresh.
                    return;
                }
                AddFoxRunMembers(
                    (ns, type.Name),
                    members,
                    byClass,
                    manifestMembers,
                    reflectionMembers);
            }, out complete);

            var result = new FoxRunScanResult(byClass, manifestMembers, reflectionMembers, complete);
            if (ignoreReflectionTypeLoadExceptions && complete)
            {
                _scanAssemblyFingerprint = fingerprint;
                _cachedFoxRunScan = result;
            }
            return result;
        }

        private static void AddFoxRunMembers(
            (string Ns, string ClassName) key,
            List<MemberData> members,
            Dictionary<(string Ns, string ClassName), List<MemberData>> byClass,
            List<FoxRunManifestMember> manifestMembers,
            List<FoxRunReflectionGenerationMember> reflectionMembers)
        {
            if (members == null || members.Count == 0)
                return;

            if (!byClass.TryGetValue(key, out var list))
                byClass[key] = list = new List<MemberData>();

            foreach (var member in members)
            {
                list.Add(member);
                manifestMembers.Add(member.ToManifestMember());
                reflectionMembers.Add(member.ToReflectionMember());
            }
        }

        private static void VisitLoadedFoxRunComponentTypes(
            bool ignoreReflectionTypeLoadExceptions,
            Action<Assembly, Type> visitor,
            out bool complete)
        {
            complete = true;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    foreach (var type in LoadedFoxRunComponentTypes(asm))
                        visitor(asm, type);
                }
                catch (ReflectionTypeLoadException ex)
                {
                    if (!ignoreReflectionTypeLoadExceptions)
                        throw;
                    WarnSkippedAssembly(asm, ex);
                    complete = false;
                    // Non-build Editor refreshes may remain best-effort. The
                    // Player generation boundary calls this traversal with
                    // ignoreReflectionTypeLoadExceptions: false and therefore
                    // propagates the incomplete discovery as a terminal error.
                }
            }
        }

        private static IEnumerable<Type> LoadedFoxRunComponentTypes(Assembly assembly)
            => assembly.GetTypes().Where(type => typeof(MonoBehaviour).IsAssignableFrom(type)
                                                 && AssumePartialWasEnforcedBySourceGenerator(type));

        private static string GetLoadedAssemblyFingerprint()
        {
            return string.Join("\u001f", AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly =>
                {
                    var name = assembly.FullName ?? assembly.GetName().Name ?? string.Empty;
                    string moduleVersionId;
                    try
                    {
                        moduleVersionId = assembly.ManifestModule.ModuleVersionId.ToString("D");
                    }
                    catch
                    {
                        moduleVersionId = string.Empty;
                    }
                    return name + "|" + moduleVersionId;
                })
                .OrderBy(name => name, StringComparer.Ordinal));
        }

        /// <summary>
        /// Documents the build-time partial-class enforcement boundary.
        /// <para>Runtime detection is not possible because the CLR erases partial
        /// metadata. The build pipeline assumes every <c>MonoBehaviour</c> with
        /// <c>[FoxRun]</c> members was declared partial; the Roslyn ISG enforces this
        /// at Editor compile time via FOXRUN001.</para>
        /// </summary>
        static bool AssumePartialWasEnforcedBySourceGenerator(Type type)
        {
            // Partial classes have no CLR metadata. This is intentionally a named
            // no-op so callers do not mistake it for a runtime filter: FOXRUN001
            // is enforced by the Roslyn generator during Editor compilation.
            return true;
        }

        /// <summary>
        /// Keeps the reflection fallback on the same representable host identity
        /// contract as the Roslyn generator. The model stores only a namespace
        /// and one simple, non-generic top-level class name, so silently
        /// flattening another CLR shape would generate a different partial type.
        /// </summary>
        private static void ValidatePhysicalHostIdentity(Type type)
        {
            if (type == null)
                throw CreateUnsupportedHostIdentityException(
                    "FOXRUN623",
                    "<unknown>",
                    "the declaring type is unavailable");

            if (type.IsNested)
                throw CreateUnsupportedHostIdentityException(
                    "FOXRUN623",
                    type.FullName,
                    "nested declaring types are not supported");

            if (type.IsGenericType || type.ContainsGenericParameters)
                throw CreateUnsupportedHostIdentityException(
                    "FOXRUN623",
                    type.FullName,
                    "generic declaring types are not supported");

            if (!type.IsClass)
                throw CreateUnsupportedHostIdentityException(
                    "FOXRUN623",
                    type.FullName,
                    "only class declaring types are supported");

            if (type.IsAbstract && type.IsSealed)
                throw CreateUnsupportedHostIdentityException(
                    "FOXRUN623",
                    type.FullName,
                    "static declaring classes are not supported");

            if (IsRecordClass(type))
                throw CreateUnsupportedHostIdentityException(
                    "FOXRUN623",
                    type.FullName,
                    "record declaring types are not supported");

            ValidatePhysicalHostIdentity(
                type.Namespace ?? string.Empty,
                type.Name,
                "FOXRUN623");
        }

        private static bool TryValidatePhysicalHostIdentity(
            Type type,
            bool bestEffort)
        {
            try
            {
                ValidatePhysicalHostIdentity(type);
                return true;
            }
            catch (InvalidOperationException ex) when (bestEffort)
            {
                WarnSkippedHost(type, ex);
                return false;
            }
        }

        internal static void ValidatePhysicalHostIdentity(
            string ns,
            string className,
            string diagnosticId = "FOXRUN623")
        {
            var identity = string.IsNullOrEmpty(ns)
                ? className ?? string.Empty
                : ns + "." + (className ?? string.Empty);
            if (string.IsNullOrEmpty(className)
                || className.IndexOf('`') >= 0
                || className.IndexOf('+') >= 0
                || className.IndexOf('<') >= 0
                || className.IndexOf('>') >= 0)
            {
                throw CreateUnsupportedHostIdentityException(
                    diagnosticId,
                    identity,
                    "the declaring class name is not representable");
            }

            foreach (var component in string.IsNullOrEmpty(ns)
                         ? Array.Empty<string>()
                         : ns.Split('.'))
            {
                if (component.Length == 0)
                {
                    throw CreateUnsupportedHostIdentityException(
                        diagnosticId,
                        identity,
                        "empty namespace components are not supported");
                }
            }
        }

        private static bool IsRecordClass(Type type)
        {
            if (type == null)
                return false;

            // The compiler-generated <Clone>$ member is unique to record
            // classes and survives metadata-only reflection.
            return type.GetMethod(
                       "<Clone>$",
                       BindingFlags.Instance
                       | BindingFlags.Public
                       | BindingFlags.NonPublic)
                   != null;
        }

        private static InvalidOperationException CreateUnsupportedHostIdentityException(
            string diagnosticId,
            string target,
            string reason)
            => new InvalidOperationException(
                (diagnosticId ?? "FOXRUN623")
                + " Error: "
                + (target ?? "<unknown>")
                + ": FoxRun declaring host identity cannot be represented; "
                + (reason ?? "unsupported host shape")
                + ".");

        /// <summary>
        /// Reflects over all instance fields and properties (public and non-public,
        /// declared only) on the given type and collects <c>[FoxRun]</c> attributed
        /// members as <c>MemberData</c> entries.
        /// </summary>
        static List<MemberData> ScanType(Type type)
        {
            var result = new List<MemberData>();
            var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;
            var ns = type.Namespace ?? "";
            var cn = type.Name;
            var aggregateMessage = ReadFoxRunMessageAttributeSnapshot(type);
            var aggregateSchema = aggregateMessage == null
                ? string.Empty
                : string.IsNullOrWhiteSpace(aggregateMessage.SchemaName)
                    ? (string.IsNullOrEmpty(ns) ? cn : ns + "." + cn)
                    : aggregateMessage.SchemaName;

            foreach (var fi in type.GetFields(flags))
            {
                var attrs = ReadFoxRunAttributeSnapshots(fi);
                foreach (var a in attrs)
                {
                    if (a.Mode != (int)FoxRunFlow.Publish
                        && fi.IsInitOnly
                        && !(fi.FieldType.IsGenericType
                             && fi.FieldType.GetGenericTypeDefinition() == typeof(FoxRunStream<>)))
                        throw CreateInboundTargetNotWritableException(type, fi.Name, "field", "readonly fields");
                    result.Add(new MemberData(
                        fi.Name, fi.FieldType, "field", ns, cn, a.Topic, a.Hz, a.SchemaName,
                        a.Policy, a.Tolerance, fi.MetadataToken, "",
                        a.OnlyIf, mode: a.Mode, encoding: a.Encoding, protobufFieldNumber: a.ProtobufFieldNumber,
                        reliability: a.Reliability,
                        durability: a.Durability,
                        history: a.History,
                        depth: a.Depth,
                        publishTransportIds: a.PublishTransportIds,
                        subscribeTransportId: a.SubscribeTransportId,
                        namedArgumentPresence: a.NamedArgumentPresence,
                        conditionMemberKind: ResolveConditionMemberKind(
                            type,
                            a.OnlyIf,
                            a.NamedArgumentPresence)));
                }

                var aggregateField = fi.GetCustomAttribute<FoxRunFieldAttribute>();
                if (aggregateMessage != null && aggregateField != null)
                {
                    var aggregatePresence = aggregateMessage.NamedArgumentPresence
                        | ReadFoxRunFieldPresence(fi);
                    result.Add(new MemberData(
                        fi.Name, fi.FieldType, "field", ns, cn, aggregateMessage.Topic, aggregateMessage.Hz, aggregateSchema,
                        aggregateMessage.Policy, aggregateMessage.Tolerance, fi.MetadataToken, "",
                        aggregateMessage.OnlyIf, isAggregateMember: true, jsonFieldName: aggregateField.JsonName,
                        encoding: aggregateMessage.Encoding, protobufFieldNumber: aggregateField.ProtobufFieldNumber,
                        publishTransportIds: aggregateMessage.PublishTransportIds,
                        reliability: aggregateMessage.Reliability,
                        durability: aggregateMessage.Durability,
                        history: aggregateMessage.History,
                        depth: aggregateMessage.Depth,
                        namedArgumentPresence: aggregatePresence,
                        conditionMemberKind: ResolveConditionMemberKind(
                            type,
                            aggregateMessage.OnlyIf,
                            aggregateMessage.NamedArgumentPresence)));
                }
            }
            foreach (var pi in type.GetProperties(flags))
            {
                var attrs = ReadFoxRunAttributeSnapshots(pi);
                foreach (var a in attrs)
                {
                    if (a.Mode != (int)FoxRunFlow.Publish && !FoxRunReflectionTypeShapeBuilder.HasAssignableSetter(pi))
                        throw CreateInboundTargetNotWritableException(type, pi.Name, "property", "properties without assignable setters");
                    result.Add(new MemberData(
                        pi.Name, pi.PropertyType, "property", ns, cn, a.Topic, a.Hz, a.SchemaName,
                        a.Policy, a.Tolerance, pi.MetadataToken, "",
                        a.OnlyIf, mode: a.Mode, encoding: a.Encoding, protobufFieldNumber: a.ProtobufFieldNumber,
                        reliability: a.Reliability,
                        durability: a.Durability,
                        history: a.History,
                        depth: a.Depth,
                        publishTransportIds: a.PublishTransportIds,
                        subscribeTransportId: a.SubscribeTransportId,
                        namedArgumentPresence: a.NamedArgumentPresence,
                        conditionMemberKind: ResolveConditionMemberKind(
                            type,
                            a.OnlyIf,
                            a.NamedArgumentPresence)));
                }

                var aggregateField = pi.GetCustomAttribute<FoxRunFieldAttribute>();
                if (aggregateMessage != null && aggregateField != null)
                {
                    var aggregatePresence = aggregateMessage.NamedArgumentPresence
                        | ReadFoxRunFieldPresence(pi);
                    result.Add(new MemberData(
                        pi.Name, pi.PropertyType, "property", ns, cn, aggregateMessage.Topic, aggregateMessage.Hz, aggregateSchema,
                        aggregateMessage.Policy, aggregateMessage.Tolerance, pi.MetadataToken, "",
                        aggregateMessage.OnlyIf, isAggregateMember: true, jsonFieldName: aggregateField.JsonName,
                        encoding: aggregateMessage.Encoding, protobufFieldNumber: aggregateField.ProtobufFieldNumber,
                        publishTransportIds: aggregateMessage.PublishTransportIds,
                        reliability: aggregateMessage.Reliability,
                        durability: aggregateMessage.Durability,
                        history: aggregateMessage.History,
                        depth: aggregateMessage.Depth,
                        namedArgumentPresence: aggregatePresence,
                        conditionMemberKind: ResolveConditionMemberKind(
                            type,
                            aggregateMessage.OnlyIf,
                            aggregateMessage.NamedArgumentPresence)));
                }
            }
            return result;
        }

        private static FoxRunConditionMemberKind ResolveConditionMemberKind(
            Type declaringType,
            string conditionName,
            FoxRunNamedArgumentPresence presence)
            => FoxRunReflectionConditionMemberResolver.Resolve(
                declaringType,
                conditionName,
                presence);

        private static InvalidOperationException CreateInboundTargetNotWritableException(
            Type type,
            string memberName,
            string memberKind,
            string unsupportedShape)
        {
            var target = (type == null ? "<unknown>" : type.FullName) + "." + (memberName ?? "<unknown>");
            return new InvalidOperationException(
                "FOXRUN203 Error: " + target
                + ": FoxRun inbound " + memberKind
                + " target must be writable; " + unsupportedShape
                + " cannot receive Subscribe or PublishAndSubscribe messages.");
        }

        private sealed class FoxRunScanResult
        {
            public readonly Dictionary<(string Ns, string ClassName), List<MemberData>> ByClass;
            public readonly List<FoxRunManifestMember> ManifestMembers;
            public readonly List<FoxRunReflectionGenerationMember> ReflectionMembers;
            public readonly bool IsComplete;

            public FoxRunScanResult(
                Dictionary<(string Ns, string ClassName), List<MemberData>> byClass,
                List<FoxRunManifestMember> manifestMembers,
                List<FoxRunReflectionGenerationMember> reflectionMembers,
                bool isComplete = true)
            {
                ByClass = byClass;
                ManifestMembers = manifestMembers;
                ReflectionMembers = reflectionMembers;
                IsComplete = isComplete;
            }
        }

        private sealed class FoxRunAndServiceScanResult
        {
            public readonly FoxRunScanResult FoxRun;
            public readonly FoxServiceScanResult Services;
            public readonly List<(string AsmName, string Ns, string ClassName)> FoxRunTypes;

            public FoxRunAndServiceScanResult(
                FoxRunScanResult foxRun,
                FoxServiceScanResult services,
                List<(string AsmName, string Ns, string ClassName)> foxRunTypes)
            {
                FoxRun = foxRun;
                Services = services;
                FoxRunTypes = foxRunTypes;
            }
        }

        private static void WarnSkippedAssembly(Assembly asm, ReflectionTypeLoadException ex)
        {
            var assemblyName = asm == null ? "<unknown>" : asm.GetName().Name;
            Debug.LogWarning(
                "[FoxrunCodeGenerator] Skipped assembly '" + assemblyName + "' while scanning [FoxRun] members because type loading failed. " +
                LoaderExceptionSummary(ex));
        }

        private static void WarnSkippedHost(Type type, InvalidOperationException ex)
        {
            var hostName = type == null ? "<unknown>" : type.FullName;
            Debug.LogWarning(
                "[FoxrunCodeGenerator] Skipped FoxRun host '"
                + (hostName ?? "<unknown>")
                + "' during best-effort Editor discovery: "
                + (ex == null ? "unsupported host identity." : ex.Message));
        }

        private static string LoaderExceptionSummary(ReflectionTypeLoadException ex)
        {
            if (ex == null || ex.LoaderExceptions == null || ex.LoaderExceptions.Length == 0)
                return "No LoaderExceptions were provided.";

            var messages = ex.LoaderExceptions
                .Where(loader => loader != null)
                .Select(loader => loader.GetType().Name + ": " + loader.Message)
                .Take(3)
                .ToList();
            if (messages.Count == 0)
                return "LoaderExceptions contained no exception details.";

            if (ex.LoaderExceptions.Length > messages.Count)
                messages.Add("... " + (ex.LoaderExceptions.Length - messages.Count).ToString() + " more");
            return "LoaderExceptions: " + string.Join(" | ", messages);
        }
    }
}
