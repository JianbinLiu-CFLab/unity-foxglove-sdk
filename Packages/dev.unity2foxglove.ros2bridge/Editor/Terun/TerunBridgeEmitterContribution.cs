// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Terun
// Purpose: Registers the Bridge-owned physical Terun emitter definition.

using System.Text;
using Unity.FoxgloveSDK.Editor;
using UnityEditor;

namespace Unity2Foxglove.Ros2Bridge.Editor
{
    [InitializeOnLoad]
    internal static class TerunBridgeEmitterContributionRegistration
    {
        static TerunBridgeEmitterContributionRegistration()
            => TerunTransportEmitterContributionRegistry.Register(
                TerunBridgeEmitterContribution.Instance);
    }

    internal sealed class TerunBridgeEmitterContribution :
        ITerunTransportEmitterContribution
    {
        internal static readonly TerunBridgeEmitterContribution Instance =
            new TerunBridgeEmitterContribution();

        private TerunBridgeEmitterContribution()
        {
        }

        public string ProviderId =>
            Ros2BridgeTransportProvider.ProviderId;

        public string HintNameSuffix => "typed-cdr";

        public void Emit(
            in TerunTransportEmitterContext context,
            StringBuilder output)
            => output.Append(
                TerunBridgeSourceEmitter.EmitBridgeContribution(
                    context.Type));
    }
}
