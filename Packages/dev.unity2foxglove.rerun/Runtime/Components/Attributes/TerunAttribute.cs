// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Attributes
// Purpose: Marks the values of a script that are recorded without further code.

using System;

namespace Terun
{
    /// <summary>
    /// Records a field or property of a <c>partial</c> MonoBehaviour. The type decides how: a string becomes a text log,
    /// a number a scalar, and a Transform or GameObject a pose. On a class, it records the pose of the object itself.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Field | AttributeTargets.Property)]
    public sealed class TerunAttribute : Attribute
    {
        public TerunAttribute(string entityPath) => EntityPath = entityPath;

        public string EntityPath { get; }

        /// <summary>
        /// How often the value is recorded per second. 0 means every frame. Without it, the value follows the default
        /// publish rate of the Manager.
        /// </summary>
        public float Hz { get; set; } = -1f;

        /// <summary>The level of a text log. Other values do not use it.</summary>
        public string Level { get; set; } = "INFO";
    }
}
