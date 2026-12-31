// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Shared/TerunManifest
// Purpose: Canonical Provider-neutral Terun manifest model.

using System;
using System.Collections.Generic;
using System.Linq;
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Unity.FoxgloveSDK.Editor
{
    public sealed class TerunCanonicalManifest
    {
        public int ManifestVersion { get; }
        public string Package { get; }
        public TerunManifestGenerator Generator { get; }
        public TerunManifestSections Sections { get; }
        public string GlobalManifestHash { get; }

        public TerunCanonicalManifest(
            int manifestVersion,
            string packageName,
            TerunManifestGenerator generator,
            TerunManifestSections sections,
            string globalManifestHash)
        {
            ManifestVersion = manifestVersion;
            Package = packageName ?? string.Empty;
            Generator =
                generator
                ?? throw new ArgumentNullException(nameof(generator));
            Sections =
                sections
                ?? throw new ArgumentNullException(nameof(sections));
            GlobalManifestHash = globalManifestHash ?? string.Empty;
        }
    }

    public sealed class TerunManifestGenerator
    {
        public string Name { get; }
        public int MajorVersion { get; }

        public TerunManifestGenerator(
            string name,
            int majorVersion)
        {
            Name = name ?? string.Empty;
            MajorVersion = majorVersion;
        }
    }

    public sealed class TerunManifestSections
    {
        public TerunManifestTerunSection Terun { get; }
        public TerunManifestSubscriptionSection Subscriptions { get; }

        public TerunManifestSections(
            TerunManifestTerunSection terun)
            : this(
                terun,
                new TerunManifestSubscriptionSection(
                    string.Empty,
                    Array.Empty<
                        TerunManifestSubscriptionBinding>()))
        {
        }

        public TerunManifestSections(
            TerunManifestTerunSection terun,
            TerunManifestSubscriptionSection subscriptions)
        {
            Terun =
                terun
                ?? throw new ArgumentNullException(nameof(terun));
            Subscriptions =
                subscriptions
                ?? throw new ArgumentNullException(
                    nameof(subscriptions));
        }
    }

    public sealed class TerunManifestTerunSection
    {
        public string ManifestHash { get; }
        public IReadOnlyList<TerunManifestType> Types { get; }

        public TerunManifestTerunSection(
            string manifestHash,
            IReadOnlyList<TerunManifestType> types)
        {
            ManifestHash = manifestHash ?? string.Empty;
            Types = new List<TerunManifestType>(
                    types
                    ?? Array.Empty<TerunManifestType>())
                .AsReadOnly();
        }
    }

    public sealed class TerunManifestType
    {
        public string DeclaringType { get; }
        public IReadOnlyList<TerunManifestContract> Contracts { get; }

        public TerunManifestType(
            string declaringType,
            IReadOnlyList<TerunManifestContract> contracts)
        {
            DeclaringType = declaringType ?? string.Empty;
            Contracts = new List<TerunManifestContract>(
                    contracts
                    ?? Array.Empty<TerunManifestContract>())
                .AsReadOnly();
        }
    }

    public sealed class TerunManifestPolicy
    {
        public string Mode { get; }
        public float Hz { get; }
        public float Tolerance { get; }

        public TerunManifestPolicy(
            string mode,
            float hz,
            float tolerance)
        {
            Mode = mode ?? string.Empty;
            Hz = hz;
            Tolerance = tolerance;
        }
    }
}
