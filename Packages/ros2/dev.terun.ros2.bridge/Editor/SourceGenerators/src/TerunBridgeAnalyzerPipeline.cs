// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: ROS2 Bridge Terun source generator
// Purpose: Register and emit only the Bridge-owned physical contribution.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Unity.FoxgloveSDK.Editor;
using Unity2Foxglove.Ros2Bridge.Editor;

namespace Unity.FoxgloveSDK.SourceGenerators
{
    internal static class TerunProviderAnalyzer
    {
        internal static void Register(
            IncrementalGeneratorInitializationContext context,
            IncrementalValuesProvider<MemberData> members)
        {
            context.RegisterSourceOutput(
                members.Collect(),
                static (productionContext, items) =>
                    Generate(productionContext, items));
        }

        private static void Generate(
            SourceProductionContext context,
            ImmutableArray<MemberData> items)
        {
            var members =
                new List<TerunRoslynGenerationMember>();
            var firstByClass =
                new Dictionary<
                    (string Ns, string ClassName),
                    MemberData>();
            var locationsByMember =
                new Dictionary<string, Location>(
                    StringComparer.Ordinal);
            foreach (var item in items)
            {
                if (item == null)
                {
                    continue;
                }

                if (item.DiagnosticLocation != null)
                {
                    if (string.Equals(
                            item.DiagnosticId,
                            "TERUN623",
                            StringComparison.Ordinal))
                    {
                        context.ReportDiagnostic(
                            Diagnostic.Create(
                                TerunBridgeDiagnostics.HostIdentity,
                                item.DiagnosticLocation,
                                string.IsNullOrEmpty(item.DiagnosticMessage)
                                    ? "unsupported host shape"
                                    : item.DiagnosticMessage));
                    }
                    continue;
                }

                item.AppendRoslynMembers(members);
                var key = (item.Ns, item.ClassName);
                if (!firstByClass.ContainsKey(key))
                    firstByClass.Add(key, item);
                locationsByMember[MemberKey(
                    item.Ns,
                    item.ClassName,
                    item.MemberName)] = item.MemberLocation;
            }

            if (members.Count == 0)
                return;

            var model =
                TerunRoslynGenerationModelLowerer
                    .Lower(members);
            var invalid =
                new HashSet<string>(
                    TerunGenerationModelValidator
                        .Validate(model)
                        .Where(diagnostic =>
                            string.Equals(
                                diagnostic.Severity,
                                "Error",
                                StringComparison.Ordinal))
                        .Select(DeclaringType),
                    StringComparer.Ordinal);
            var reportedBridgeDiagnostics =
                new HashSet<string>(StringComparer.Ordinal);
            foreach (var type in model.Types)
            foreach (var member in type.Members)
            {
                if (TerunBridgeSourceEmitter
                    .TryValidateExplicitBridgeMember(
                        member,
                        out var diagnosticId,
                        out var reason))
                {
                    continue;
                }

                invalid.Add(type.DeclaringType);
                var memberKey = MemberKey(
                    type.Namespace,
                    type.ClassName,
                    member.MemberName);
                if (!reportedBridgeDiagnostics.Add(
                        memberKey + "\n" + diagnosticId))
                {
                    continue;
                }

                var location = locationsByMember.TryGetValue(
                    memberKey,
                    out var exactLocation)
                    ? exactLocation
                    : firstByClass.TryGetValue(
                        (type.Namespace, type.ClassName),
                        out var first)
                        ? first.MemberLocation
                        : Location.None;
                context.ReportDiagnostic(
                    Diagnostic.Create(
                        TerunBridgeDiagnostics.For(
                            diagnosticId),
                        location,
                        reason));
            }

            ReportHintCollisions(
                context,
                model.Types,
                firstByClass,
                invalid);

            foreach (var type in model.Types)
            {
                if (invalid.Contains(type.DeclaringType)
                    || !firstByClass.TryGetValue(
                        (type.Namespace, type.ClassName),
                        out var first)
                    || !first.IsPartial)
                {
                    continue;
                }

                var source =
                    TerunBridgeSourceEmitter
                        .EmitBridgeContribution(type);
                if (string.IsNullOrWhiteSpace(source))
                    continue;
                context.AddSource(
                    TerunBridgeSourceEmitter
                        .GeneratedSourceName(
                            type.Namespace,
                            type.ClassName),
                    source);
            }
        }

        private static string DeclaringType(
            TerunGenerationDiagnostic diagnostic)
        {
            if (diagnostic == null)
                return string.Empty;
            var target = diagnostic.Target
                         ?? string.Empty;
            var member = diagnostic.MemberName
                         ?? string.Empty;
            if (member.Length == 0)
                return target;
            var suffix = "." + member;
            return target.EndsWith(
                suffix,
                StringComparison.Ordinal)
                ? target.Substring(
                    0,
                    target.Length - suffix.Length)
                : target;
        }

        private static string MemberKey(
            string ns,
            string className,
            string memberName)
            => (string.IsNullOrEmpty(ns)
                    ? className ?? string.Empty
                    : ns + "." + className)
               + "\n"
               + (memberName ?? string.Empty);

        private static void ReportHintCollisions(
            SourceProductionContext context,
            IReadOnlyList<TerunGenerationType> types,
            IReadOnlyDictionary<(string Ns, string ClassName), MemberData> firstByClass,
            ISet<string> invalid)
        {
            var owners = new Dictionary<string, TerunGenerationType>(StringComparer.OrdinalIgnoreCase);
            var reported = new HashSet<string>(StringComparer.Ordinal);
            foreach (var type in types ?? Array.Empty<TerunGenerationType>())
            {
                if (type == null)
                    continue;
                var hint = TerunBridgeSourceEmitter.GeneratedSourceName(
                    type.Namespace,
                    type.ClassName);
                if (!owners.TryGetValue(hint, out var owner))
                {
                    owners.Add(hint, type);
                    continue;
                }

                if (string.Equals(
                        owner.DeclaringType,
                        type.DeclaringType,
                        StringComparison.Ordinal))
                    continue;

                foreach (var conflict in new[] { owner, type })
                {
                    invalid.Add(conflict.DeclaringType);
                    if (!reported.Add(conflict.DeclaringType))
                        continue;
                    if (!firstByClass.TryGetValue(
                            (conflict.Namespace, conflict.ClassName),
                            out var first))
                        continue;
                    context.ReportDiagnostic(
                        Diagnostic.Create(
                            TerunBridgeDiagnostics.HostIdentity,
                            first.MemberLocation,
                            "generated source hint '"
                            + hint
                            + "' collides for declaring hosts '"
                            + owner.DeclaringType
                            + "' and '"
                            + type.DeclaringType
                            + "'"));
                }
            }
        }
    }
}
