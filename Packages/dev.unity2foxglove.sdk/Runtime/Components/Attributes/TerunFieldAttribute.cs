// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Attributes
// Purpose: Terun aggregate field attribute for class-level wire-contract topics.

using System;
using Terun;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>
    /// Marks a field or property as part of the containing
    /// <see cref="TerunMessageAttribute"/> aggregate payload.
    /// </summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = false)]
    public sealed class TerunFieldAttribute : Attribute
    {
        /// <summary>Optional JSON property name. Defaults to the member name without leading underscores.</summary>
        public string JsonName { get; }

        /// <summary>Alias for <see cref="JsonName"/>.</summary>
        public string Name => JsonName;

        /// <summary>
        /// Optional pinned Protobuf field number for this aggregate member.
        /// Zero uses the generated stable field number.
        /// </summary>
        public int ProtobufFieldNumber { get; set; }

        /// <summary>Create a Terun aggregate field using the default JSON name.</summary>
        public TerunFieldAttribute()
            : this(string.Empty)
        {
        }

        /// <summary>Create a Terun aggregate field with an explicit JSON name.</summary>
        public TerunFieldAttribute(string name)
        {
            JsonName = name ?? string.Empty;
        }
    }
}
