// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Attributes
// Purpose: Terun aggregate message attribute for class-level wire-contract topics.

using System;
using Terun;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>
    /// Declares a class-level Terun message. Members marked with
    /// <see cref="TerunFieldAttribute"/> are grouped into one topic payload.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class TerunMessageAttribute : Attribute
    {
        /// <summary>Foxglove topic name for the aggregate payload.</summary>
        public string Topic { get; }

        /// <summary>
        /// Optional output rate in Hz. For <see cref="TerunPolicy.Change"/>,
        /// a positive value also enables periodic heartbeats.
        /// </summary>
        public float Hz { get; set; } = -1f;

        /// <summary>Optional schema name. Defaults to the declaring type when empty.</summary>
        public string SchemaName { get; set; }

        /// <summary>Scheduling policy for the aggregate topic.</summary>
        public TerunPolicy Policy { get; set; } = TerunPolicy.FixedRate;

        /// <summary>
        /// Stable transport Provider IDs used for aggregate publishing.
        /// Omission inherits the frozen publish profile; an explicit array
        /// replaces it. IDs are canonicalized with ordinal ordering.
        /// </summary>
        public string[] PublishTransportIds { get; set; }

        /// <summary>
        /// Foxglove encoding when the effective targets include Foxglove.
        /// Omission inherits the frozen Publish Profile.
        /// </summary>
        public TerunEncoding Encoding { get; set; }

        /// <summary>Optional transport-neutral reliability intent.</summary>
        public TerunDeliveryReliability Reliability { get; set; }

        /// <summary>Optional transport-neutral durability intent.</summary>
        public TerunDeliveryDurability Durability { get; set; }

        /// <summary>Optional transport-neutral history intent.</summary>
        public TerunDeliveryHistory History { get; set; }

        /// <summary>Optional positive Keep Last depth.</summary>
        public int Depth { get; set; }

        /// <summary>Tolerance for supported numeric change detection.</summary>
        public float Tolerance { get; set; } = 0f;

        /// <summary>
        /// Optional bool field, property, or zero-argument method that must be
        /// true before publishing.
        /// </summary>
        public string OnlyIf { get; set; } = string.Empty;

        /// <summary>Create a class-level Terun message for the given topic.</summary>
        public TerunMessageAttribute(string topic)
        {
            Topic = topic ?? throw new ArgumentNullException(nameof(topic));
        }
    }
}
