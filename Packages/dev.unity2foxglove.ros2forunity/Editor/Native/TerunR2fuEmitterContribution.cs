// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native.Editor
// Purpose: R2FU physical-generation contribution for typed Terun bindings.

#if UNITY_EDITOR
using System.Text;
using Unity.FoxgloveSDK.Editor;
using UnityEditor;

namespace Unity2Foxglove.Ros2ForUnity.Native.Editor
{
    [InitializeOnLoad]
    internal static class TerunR2fuEmitterContributionRegistration
    {
        static TerunR2fuEmitterContributionRegistration()
            => TerunTransportEmitterContributionRegistry.Register(
                TerunR2fuEmitterContribution.Instance);
    }

    internal sealed class TerunR2fuEmitterContribution :
        ITerunTransportEmitterContribution
    {
        internal static readonly TerunR2fuEmitterContribution Instance =
            new TerunR2fuEmitterContribution();

        private TerunR2fuEmitterContribution()
        {
        }

        public string ProviderId => TerunRos2TransportProvider.IdValue;

        public string HintNameSuffix => "typed-ros2";

        public void Emit(
            in TerunTransportEmitterContext context,
            StringBuilder output)
            => output.Append(
                TerunR2fuSourceEmitter.Emit(
                    context.Type));
    }
}
#endif
