// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor
// Purpose: Finds and draws the control page that belongs to the inspected RerunManager.

using Unity.RerunSDK.Unity;
using Unity.RerunSDK.Unity.Control;
using UnityEditor;
using UnityEngine;

namespace Unity.RerunSDK.Editor
{
    public partial class RerunManagerEditor
    {
        private static void DrawControlBridge(RerunManager manager)
        {
            var resolution = ResolveControlBridge(manager);
            if (resolution.Status == RerunControlBridgeStatus.None)
            {
                EditorGUILayout.LabelField("Bridge", "Not found");
                return;
            }
            if (resolution.Status == RerunControlBridgeStatus.Ambiguous)
            {
                EditorGUILayout.HelpBox(resolution.Message, MessageType.Warning);
                return;
            }

            var bridge = resolution.Bridge;
            EditorGUILayout.LabelField("Control URL", string.IsNullOrEmpty(bridge.ControlUrl) ? "-" : bridge.ControlUrl);
            EditorGUILayout.LabelField("Command Count", bridge.CommandCount.ToString());
            if (!string.IsNullOrEmpty(bridge.AuthorizedControlUrl) &&
                GUILayout.Button("Open Authorized Control Panel"))
            {
                bridge.OpenAuthorizedControlPanel();
            }
        }

        internal enum RerunControlBridgeStatus
        {
            None,
            Matched,
            Ambiguous,
        }

        internal readonly struct RerunControlBridgeResolution
        {
            public RerunControlBridgeStatus Status { get; }
            public RerunInteractiveControlBridge Bridge { get; }
            public string Message { get; }

            public RerunControlBridgeResolution(
                RerunControlBridgeStatus status,
                RerunInteractiveControlBridge bridge,
                string message)
            {
                Status = status;
                Bridge = bridge;
                Message = message ?? string.Empty;
            }
        }

        internal static RerunControlBridgeResolution ResolveControlBridge(RerunManager manager)
        {
            var bridges = FindAllControlBridges();
            if (bridges.Length == 0)
                return new RerunControlBridgeResolution(RerunControlBridgeStatus.None, null, string.Empty);

            RerunInteractiveControlBridge explicitMatch = null;
            var explicitCount = 0;
            RerunInteractiveControlBridge unassignedMatch = null;
            var unassignedCount = 0;

            for (var i = 0; i < bridges.Length; i++)
            {
                var candidate = bridges[i];
                if (candidate == null)
                    continue;

                if (candidate.AssignedManager == manager && manager != null)
                {
                    explicitMatch = candidate;
                    explicitCount++;
                }
                else if (candidate.AssignedManager == null)
                {
                    unassignedMatch = candidate;
                    unassignedCount++;
                }
            }

            if (explicitCount == 1)
                return new RerunControlBridgeResolution(RerunControlBridgeStatus.Matched, explicitMatch, string.Empty);

            if (explicitCount > 1)
            {
                return new RerunControlBridgeResolution(
                    RerunControlBridgeStatus.Ambiguous,
                    null,
                    "Multiple control bridges are assigned to this RerunManager; inspect each bridge component directly.");
            }

            if (unassignedCount == 0 || manager == null || !manager.isActiveAndEnabled)
                return new RerunControlBridgeResolution(RerunControlBridgeStatus.None, null, string.Empty);

            var managers = FindAllManagers();
            if (managers.Length == 1 && managers[0] == manager && unassignedCount == 1)
                return new RerunControlBridgeResolution(RerunControlBridgeStatus.Matched, unassignedMatch, string.Empty);

            return new RerunControlBridgeResolution(
                RerunControlBridgeStatus.Ambiguous,
                null,
                "Multiple managers or unassigned control bridges exist; assign the bridge's Manager field explicitly to open its panel from this Inspector.");
        }

        private static RerunInteractiveControlBridge[] FindAllControlBridges()
        {
#if UNITY_2023_1_OR_NEWER
            return UnityEngine.Object.FindObjectsByType<RerunInteractiveControlBridge>(
                FindObjectsInactive.Exclude, FindObjectsSortMode.None);
#else
            return UnityEngine.Object.FindObjectsOfType<RerunInteractiveControlBridge>();
#endif
        }

        private static RerunManager[] FindAllManagers()
        {
#if UNITY_2023_1_OR_NEWER
            return UnityEngine.Object.FindObjectsByType<RerunManager>(
                FindObjectsInactive.Exclude, FindObjectsSortMode.None);
#else
            return UnityEngine.Object.FindObjectsOfType<RerunManager>();
#endif
        }
    }
}
