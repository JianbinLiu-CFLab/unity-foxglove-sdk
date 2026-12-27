// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor
// Purpose: Provides Unity Editor Inspector preflight diagnostic models, repair actions, and shared SerializedObject helpers.

using System;
using System.Collections.Generic;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Transport.Grpc;
using Unity.RerunSDK.Unity;
using UnityEditor;
using UnityEngine;

namespace Unity.RerunSDK.Editor
{
    internal enum RerunInspectorDiagnosticSeverity
    {
        Info,
        Warning,
        Error,
    }

    internal enum RerunInspectorRepairAction
    {
        None,
        ResetRecordingPath,
        ClearViewerExecutablePath,
        ResetLiveDefaults,
        EnableRunInBackground,
        AssignFoundManager,
    }

    internal sealed class RerunInspectorDiagnostic
    {
        public RerunInspectorDiagnosticSeverity Severity { get; }
        public string Message { get; }
        public RerunInspectorRepairAction RepairAction { get; }
        public string RepairLabel { get; }
        public UnityEngine.Object RepairContext { get; }

        public bool HasRepair => RepairAction != RerunInspectorRepairAction.None;

        public RerunInspectorDiagnostic(
            RerunInspectorDiagnosticSeverity severity,
            string message,
            RerunInspectorRepairAction repairAction = RerunInspectorRepairAction.None,
            string repairLabel = null,
            UnityEngine.Object repairContext = null)
        {
            Severity = severity;
            Message = message;
            RepairAction = repairAction;
            RepairLabel = repairLabel;
            RepairContext = repairContext;
        }
    }

    internal static class RerunInspectorDiagnostics
    {
        internal const string NoIssues = "No preflight issues detected.";
        internal const int DefaultConnectTimeoutMs = 3000;
        internal const int DefaultReconnectDelayMs = 1000;
        internal const int DefaultMaxLiveQueueMessages = 2048;
        internal const long DefaultMaxLiveQueueBytes = RerunGrpcClient.DefaultMaxQueueBytes;
        internal const long DefaultMaxLiveSingleMessageBytes = RerunGrpcClient.DefaultMaxSingleMessageBytes;
        internal const int DefaultLiveWriteTimeoutMs = RerunGrpcClient.DefaultWriteTimeoutMs;

        public static IReadOnlyList<RerunInspectorDiagnostic> CollectManagerDiagnostics(
            SerializedObject serializedObject,
            RerunManager manager)
        {
            return RerunManagerPreflightDiagnostics.Collect(serializedObject, manager);
        }

        public static IReadOnlyList<RerunInspectorDiagnostic> CollectPublisherDiagnostics(
            SerializedObject serializedObject,
            RerunPublisherBase publisher)
        {
            return RerunPublisherPreflightDiagnostics.Collect(serializedObject, publisher);
        }

        internal static bool ApplyRepair(
            SerializedObject serializedObject,
            RerunInspectorDiagnostic diagnostic)
        {
            if (serializedObject == null || diagnostic == null || !diagnostic.HasRepair)
                return false;

            var target = serializedObject.targetObject;
            Undo.RecordObject(target, diagnostic.RepairLabel ?? "Apply Rerun Inspector Repair");
            serializedObject.Update();

            switch (diagnostic.RepairAction)
            {
                case RerunInspectorRepairAction.ResetRecordingPath:
                    SetString(serializedObject, "_recordingDirectory", string.Empty);
                    SetString(serializedObject, "_recordingPrefix", RerunRecordingPath.DefaultPrefix);
                    break;
                case RerunInspectorRepairAction.ClearViewerExecutablePath:
                    SetString(serializedObject, "_viewerExecutablePath", string.Empty);
                    break;
                case RerunInspectorRepairAction.ResetLiveDefaults:
                    SetInt(serializedObject, "_connectTimeoutMs", DefaultConnectTimeoutMs);
                    SetInt(serializedObject, "_reconnectDelayMs", DefaultReconnectDelayMs);
                    SetInt(serializedObject, "_maxLiveQueueMessages", DefaultMaxLiveQueueMessages);
                    SetLong(serializedObject, "_maxLiveQueueBytes", DefaultMaxLiveQueueBytes);
                    SetLong(serializedObject, "_maxLiveSingleMessageBytes", DefaultMaxLiveSingleMessageBytes);
                    SetInt(serializedObject, "_liveWriteTimeoutMs", DefaultLiveWriteTimeoutMs);
                    break;
                case RerunInspectorRepairAction.EnableRunInBackground:
                    SetBool(serializedObject, "_runInBackground", true);
                    break;
                case RerunInspectorRepairAction.AssignFoundManager:
                    SetObject(serializedObject, "_manager", diagnostic.RepairContext);
                    break;
                default:
                    return false;
            }

            serializedObject.ApplyModifiedProperties();
            EditorUtility.SetDirty(target);
            return true;
        }

        internal static T EnumValue<T>(SerializedObject serializedObject, string propertyName)
            where T : struct
        {
            var prop = serializedObject.FindProperty(propertyName);
            return prop != null ? (T)Enum.ToObject(typeof(T), prop.intValue) : default;
        }

        internal static string StringValue(SerializedObject serializedObject, string propertyName)
        {
            return serializedObject.FindProperty(propertyName)?.stringValue ?? string.Empty;
        }

        internal static int IntValue(SerializedObject serializedObject, string propertyName)
        {
            return serializedObject.FindProperty(propertyName)?.intValue ?? 0;
        }

        internal static long LongValue(SerializedObject serializedObject, string propertyName)
        {
            return serializedObject.FindProperty(propertyName)?.longValue ?? 0L;
        }

        internal static float FloatValue(SerializedObject serializedObject, string propertyName)
        {
            return serializedObject.FindProperty(propertyName)?.floatValue ?? 0f;
        }

        internal static bool BoolValue(SerializedObject serializedObject, string propertyName)
        {
            return serializedObject.FindProperty(propertyName)?.boolValue ?? false;
        }

        private static void SetString(SerializedObject serializedObject, string propertyName, string value)
        {
            var prop = serializedObject.FindProperty(propertyName);
            if (prop != null)
                prop.stringValue = value;
        }

        private static void SetInt(SerializedObject serializedObject, string propertyName, int value)
        {
            var prop = serializedObject.FindProperty(propertyName);
            if (prop != null)
                prop.intValue = value;
        }

        private static void SetLong(SerializedObject serializedObject, string propertyName, long value)
        {
            var prop = serializedObject.FindProperty(propertyName);
            if (prop != null)
                prop.longValue = value;
        }

        private static void SetBool(SerializedObject serializedObject, string propertyName, bool value)
        {
            var prop = serializedObject.FindProperty(propertyName);
            if (prop != null)
                prop.boolValue = value;
        }

        private static void SetObject(
            SerializedObject serializedObject,
            string propertyName,
            UnityEngine.Object value)
        {
            var prop = serializedObject.FindProperty(propertyName);
            if (prop != null)
                prop.objectReferenceValue = value;
        }
    }
}
