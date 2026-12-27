// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components
// Purpose: Defines what the code generated for [Terun] offers to the manager.

using System.ComponentModel;

namespace Unity.RerunSDK.Unity
{
    /// <summary>
    /// What a value with [Terun] is recorded as.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public enum TerunKind
    {
        TextLog,
        Scalar,
        Transform3D,
    }
    /// <summary>
    /// One value with [Terun].
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public readonly struct TerunEntry
    {
        public TerunEntry(
            string entityPath,
            TerunKind kind,
            float hz,
            string level = "INFO")
        {
            EntityPath = entityPath;
            Kind = kind;
            Hz = hz;
            Level = string.IsNullOrEmpty(level) ? "INFO" : level;
        }

        public string EntityPath { get; }
        public TerunKind Kind { get; }
        public float Hz { get; }
        public string Level { get; }
    }
    /// <summary>
    /// A script with [Terun]. The generated part of the script implements it.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public interface ITerunSource
    {
        int Terun_EntryCount { get; }
        TerunEntry Terun_GetEntry(int index);
        void Terun_Publish(int index, RerunManager manager);
    }
}
