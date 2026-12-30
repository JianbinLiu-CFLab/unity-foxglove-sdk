// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native.Editor
// Purpose: Manager Inspector contribution for the R2FU Provider.

using System;
using System.Collections.Generic;
using System.Linq;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Unity2Foxglove.Ros2ForUnity.Editor;
using Unity2Foxglove.Ros2ForUnity.Native;

namespace Unity2Foxglove.Ros2ForUnity.Native.Editor
{
    [InitializeOnLoad]
    internal sealed class TerunR2fuProviderDrawer :
        ITerunTransportProviderDrawer
    {
        static TerunR2fuProviderDrawer()
        {
            TerunTransportProviderDrawerRegistry.Register(
                new TerunR2fuProviderDrawer());
        }

        public string TransportId =>
            TerunRos2TransportProvider.IdValue;

        public string DisplayName =>
            "ROS 2 Native (R2FU)";

        public int Order => 200;

        public TerunTransportCapabilities Capabilities =>
            TerunTransportCapabilities.Publish
            | TerunTransportCapabilities.Subscribe;

        public void EnsureProvider(FoxgloveManager manager)
        {
            if (manager == null
                || manager.GetComponent<
                    TerunRos2TransportProvider>() != null)
            {
                return;
            }

            var provider =
                Undo.AddComponent<
                    TerunRos2TransportProvider>(
                    manager.gameObject);
            PrefabUtility
                .RecordPrefabInstancePropertyModifications(
                    provider);
            if (manager.gameObject.scene.IsValid())
            {
                EditorSceneManager.MarkSceneDirty(
                    manager.gameObject.scene);
            }
        }

        public void Draw(
            FoxgloveManager manager,
            SerializedObject managerObject)
        {
            _ = managerObject;
            if (manager == null)
                return;

            var provider =
                manager.GetComponent<
                    TerunRos2TransportProvider>();
            if (provider == null)
                return;

            EditorGUILayout.Space();
            EditorGUILayout.LabelField(
                DisplayName,
                EditorStyles.boldLabel);
            using (var providerObject =
                   new SerializedObject(provider))
            {
                providerObject.Update();
                using (new EditorGUI.DisabledScope(Application.isPlaying))
                {
                    DrawProperty(providerObject, "_publishQos", "Publish QoS");
                    DrawProperty(providerObject, "_subscribeQos", "Subscribe QoS");
                    DrawProperty(providerObject, "_nativeCopyBudgetBytes", "Native Copy Budget (bytes)");
                }
                providerObject.ApplyModifiedProperties();
            }

            TerunRos2CustomTypesupportInspector
                .DrawCustomTypesupportPreflight(
                    CollectCustomTypesupportContracts());
            TerunRos2SubscriptionDiagnosticsInspector
                .DrawTerunNativeSubscriptionDiagnostics();
        }

        private static TerunGenerationModel _cachedContractModel;
        private static IReadOnlyList<Ros2ForUnityCustomTypesupportContract> _cachedContracts;

        private static IReadOnlyList<
            Ros2ForUnityCustomTypesupportContract>
            CollectCustomTypesupportContracts()
        {
            var model =
                TerunCodeGenerator
                    .CollectReflectionGenerationModelForTransportProviders();
            if (ReferenceEquals(_cachedContractModel, model)
                && _cachedContracts != null)
            {
                return _cachedContracts;
            }

            _cachedContractModel = model;
            _cachedContracts = model.Types
                .SelectMany(type => type.Members)
                .Select(TerunR2fuTopicMember.Create)
                .Where(member =>
                    member.GeneratesRos2NativeRegistration
                    && member.Ros2ContractKind
                    == TerunRos2ContractKind.CustomDto
                    && member.Ros2CustomDtoShape != null
                    && !string.IsNullOrWhiteSpace(
                        member.Ros2CustomDtoShape
                            .PayloadIdentity))
                .Select(member => new
                    Ros2ForUnityCustomTypesupportContract(
                        TerunRos2InterfaceIdentity
                            .BuildEnvelopeMessageName(
                                member.Ros2CustomDtoShape
                                    .PayloadIdentity),
                        DirectionalPolicyLabel(member)))
                .GroupBy(
                    contract =>
                        contract.CanonicalEnvelopeType
                        + "\u001f"
                        + contract.DirectionalPolicy,
                    StringComparer.Ordinal)
                .Select(group => group.First())
                .OrderBy(
                    contract =>
                        contract.CanonicalEnvelopeType,
                    StringComparer.Ordinal)
                .ThenBy(
                    contract =>
                        contract.DirectionalPolicy,
                    StringComparer.Ordinal)
                .ToArray();
            return _cachedContracts;
        }

        private static string DirectionalPolicyLabel(
            TerunR2fuTopicMember member)
        {
            var direction = member.Mode == 1
                ? "Outbound"
                : member.Mode == 2
                    ? "Inbound"
                    : member.Mode == 3
                        ? "Inbound and outbound"
                        : "Direction unavailable";
            var policies = new[]
                {
                    member.QosProfile,
                    member.QosReliability,
                    member.QosDurability,
                    member.QosHistory,
                    member.QosDepth > 0
                        ? "depth " + member.QosDepth
                        : string.Empty
                }
                .Where(value =>
                    !string.IsNullOrWhiteSpace(value)
                    && !string.Equals(
                        value,
                        TerunR2fuGenerationConstants
                            .Inherit,
                        StringComparison.Ordinal))
                .ToArray();
            return direction
                   + " / "
                   + (policies.Length == 0
                       ? "Default"
                       : string.Join(", ", policies));
        }

        private static void DrawProperty(
            SerializedObject serializedObject,
            string propertyName,
            string label)
        {
            var property =
                serializedObject.FindProperty(propertyName);
            if (property != null)
            {
                EditorGUILayout.PropertyField(
                    property,
                    new GUIContent(label),
                    includeChildren: true);
            }
        }
    }
}
