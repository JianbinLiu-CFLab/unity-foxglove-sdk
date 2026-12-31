// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: Extracted from TerunCompatibilityAnalyzer.cs (TerunCompatibilityClass, TerunCompatibilityDecision, TerunCompatibilityPresence, TerunCompatibilityTopicFinding, TerunCompatibilityResult).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Unity.FoxgloveSDK.Core;

namespace Unity.FoxgloveSDK.Components
{
    public enum TerunCompatibilityClass
    {
        Unknown,
        Exact,
        PolicyOnlyChange,
        BindingOnlyChange,
        BackwardCompatible,
        ForwardCompatible,
        Breaking
    }

    public enum TerunCompatibilityDecision
    {
        Proceed,
        Warn,
        Block,
        Silent
    }

    /// <summary>Presence of a contract identity on each side of the comparison.</summary>
    public enum TerunCompatibilityPresence
    {
        Both,
        AddedInCurrent,
        RemovedFromCurrent
    }

    public sealed class TerunCompatibilityTopicFinding
    {
        public string DeclaringType { get; }
        public string Topic { get; }
        public string SchemaName { get; }
        public string Encoding { get; }
        public string Flow { get; }
        public TerunCompatibilityPresence Presence { get; }
        public bool ContractChanged { get; }
        public bool BindingChanged { get; }
        public bool PolicyChanged { get; }

        public TerunCompatibilityTopicFinding(
            string topic,
            bool contractChanged,
            bool bindingChanged,
            bool policyChanged)
            : this(topic, string.Empty, string.Empty, string.Empty,
                   TerunCompatibilityPresence.Both, contractChanged, bindingChanged, policyChanged)
        {
        }

        public TerunCompatibilityTopicFinding(
            string topic,
            string schemaName,
            string encoding,
            string flow,
            TerunCompatibilityPresence presence,
            bool contractChanged,
            bool bindingChanged,
            bool policyChanged)
            : this(topic, schemaName, encoding, flow, presence, contractChanged, bindingChanged, policyChanged, string.Empty)
        {
        }

        internal TerunCompatibilityTopicFinding(
            string topic, string schemaName, string encoding, string flow, TerunCompatibilityPresence presence,
            bool contractChanged, bool bindingChanged, bool policyChanged, string declaringType)
        {
            DeclaringType = declaringType;
            Topic = topic ?? string.Empty;
            SchemaName = schemaName ?? string.Empty;
            Encoding = encoding ?? string.Empty;
            Flow = flow ?? string.Empty;
            Presence = presence;
            ContractChanged = contractChanged;
            BindingChanged = bindingChanged;
            PolicyChanged = policyChanged;
        }

        public string Describe() => Describe(qualifyIdentity: false);

        /// <summary>
        /// Describes one contract. A topic can carry several contracts, one per encoding and flow,
        /// so the caller qualifies the line with the rest of the identity whenever the topic alone
        /// would name more than one row.
        /// </summary>
        public string Describe(bool qualifyIdentity)
        {
            var label = qualifyIdentity
                ? Topic + " [" + Encoding + "/" + Flow + "]"
                : Topic;
            if (Presence == TerunCompatibilityPresence.AddedInCurrent)
                return label + ": added";
            if (Presence == TerunCompatibilityPresence.RemovedFromCurrent)
                return label + ": removed";
            return label + ": contract " + (ContractChanged ? "changed" : "same")
                   + " / binding " + (BindingChanged ? "changed" : "same")
                   + " / policy " + (PolicyChanged ? "changed" : "same");
        }
    }

    public sealed class TerunCompatibilityResult
    {
        public TerunCompatibilityClass Classification { get; }
        public IReadOnlyList<TerunCompatibilityTopicFinding> Findings { get; }
        public string Message { get; }

        public TerunCompatibilityResult(
            TerunCompatibilityClass classification,
            IReadOnlyList<TerunCompatibilityTopicFinding> findings,
            string message)
        {
            Classification = classification;
            Findings = findings ?? Array.Empty<TerunCompatibilityTopicFinding>();
            Message = message ?? string.Empty;
        }

        public TerunCompatibilityDecision Decide(SchemaIdentityMode mode)
        {
            if (mode == SchemaIdentityMode.Off)
                return TerunCompatibilityDecision.Silent;
            if (mode == SchemaIdentityMode.Warn)
                return Classification == TerunCompatibilityClass.Exact
                    ? TerunCompatibilityDecision.Proceed
                    : TerunCompatibilityDecision.Warn;
            if (mode == SchemaIdentityMode.Compatible)
            {
                return Classification == TerunCompatibilityClass.Exact
                    || Classification == TerunCompatibilityClass.PolicyOnlyChange
                    || Classification == TerunCompatibilityClass.BackwardCompatible
                    ? TerunCompatibilityDecision.Proceed
                    : TerunCompatibilityDecision.Block;
            }
            return Classification == TerunCompatibilityClass.Exact
                ? TerunCompatibilityDecision.Proceed
                : TerunCompatibilityDecision.Block;
        }
    }
}
