// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Shared
// Purpose: Constrained Inspector labels for Terun wire policy.

using Terun;
using Unity.FoxgloveSDK.Components;
using UnityEditor;
using UnityEngine;

namespace Unity.FoxgloveSDK.Editor
{
    internal static class TerunEncodingEditorLabels
    {
        private static readonly string[] ManagerDefaultLabels = { "Protobuf", "JSON", "MessagePack" };

        public static void DrawTerunEncoding(SerializedProperty property, string label)
        {
            if (property == null)
                return;

            var rawValue = property.intValue;
            var supported = rawValue == (int)TerunEncoding.Protobuf
                || rawValue == (int)TerunEncoding.JSON
                || rawValue == (int)TerunEncoding.MessagePack;
            if (!supported)
                EditorGUILayout.HelpBox($"Stored Terun encoding value {rawValue} is unsupported. Choose an explicit replacement.", MessageType.Warning);

            var selected = rawValue switch
            {
                (int)TerunEncoding.Protobuf => 0,
                (int)TerunEncoding.JSON => 1,
                (int)TerunEncoding.MessagePack => 2,
                _ => -1
            };
            EditorGUI.BeginChangeCheck();
            selected = EditorGUILayout.Popup(label, selected, ManagerDefaultLabels);
            if (EditorGUI.EndChangeCheck() && selected >= 0 && selected < ManagerDefaultLabels.Length)
            {
                property.intValue = selected switch
                {
                    0 => (int)TerunEncoding.Protobuf,
                    1 => (int)TerunEncoding.JSON,
                    _ => (int)TerunEncoding.MessagePack
                };
            }
        }

        public static string ToDisplayLabel(TerunEncoding encoding)
        {
            switch (encoding)
            {
                case (TerunEncoding)0: return "Inherit";
                case TerunEncoding.Protobuf: return "Protobuf";
                case TerunEncoding.JSON: return "JSON";
                case TerunEncoding.MessagePack: return "MessagePack";
                default: return "Unknown";
            }
        }
    }
}
