// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor
// Purpose: Provides Unity Editor Inspector and build-time tooling for Unity2Rerun.

using Unity.RerunSDK.Unity;
using UnityEditor;

namespace Unity.RerunSDK.Editor
{
    /// <summary>
    /// Provides Unity Editor support for Rerun Scalar Publisher Editor.
    /// </summary>
    [CustomEditor(typeof(RerunScalarPublisher))]
    public class RerunScalarPublisherEditor : RerunPublisherBaseEditor
    {
        private protected override bool IsShown(string field)
        {
            var source = (RerunScalarSource)serializedObject.FindProperty("_source").enumValueIndex;
            return field switch
            {
                "_constantValue" => source == RerunScalarSource.Constant,
                "_target" => RerunScalarSourceEvaluator.IsTransformSource(source),
                _ => true
            };
        }
    }
}
