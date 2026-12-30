// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor
// Purpose: Evaluates edit-time preflight diagnostics for RerunPublisherBase and derived publishers.

using System;
using System.Collections.Generic;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Unity;
using Unity.RerunSDK.Unity.Publishers;
using UnityEditor;
using UnityEngine;

namespace Unity.RerunSDK.Editor
{
    internal static class RerunPublisherPreflightDiagnostics
    {
        private static readonly HashSet<string> ValidTextLogLevels =
            new(StringComparer.OrdinalIgnoreCase)
            {
                "INFO",
                "WARN",
                "ERROR",
                "DEBUG",
                "TRACE",
            };

        public static IReadOnlyList<RerunInspectorDiagnostic> Collect(
            SerializedObject serializedObject,
            RerunPublisherBase publisher)
        {
            var diagnostics = new List<RerunInspectorDiagnostic>();
            if (publisher == null)
                return diagnostics;

            AddManagerDiagnostics(serializedObject, diagnostics);
            AddEntityPathDiagnostics(serializedObject, publisher, diagnostics);
            AddPublishRateDiagnostics(serializedObject, publisher, diagnostics);
            AddPublisherSpecificDiagnostics(serializedObject, publisher, diagnostics);

            if (diagnostics.Count == 0)
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Info,
                    RerunInspectorDiagnostics.NoIssues));
            }

            return diagnostics;
        }

        private static void AddManagerDiagnostics(
            SerializedObject serializedObject,
            List<RerunInspectorDiagnostic> diagnostics)
        {
            var managerProp = serializedObject.FindProperty("_manager");
            var explicitManager = managerProp != null
                ? managerProp.objectReferenceValue as RerunManager
                : null;

            if (explicitManager != null)
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Info,
                    $"Manager: assigned {explicitManager.name}."));
                return;
            }

            var managers = FindSceneManagers();
            if (managers.Length == 0)
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    "No RerunManager found in the active scene. Add one or assign a Manager explicitly."));
            }
            else if (managers.Length == 1)
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Info,
                    $"Manager: auto-detect will use {managers[0].name}.",
                    RerunInspectorRepairAction.AssignFoundManager,
                    "Assign Found Manager",
                    managers[0]));
            }
            else
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    "Multiple RerunManager components found. Assign one explicitly so publisher output does not depend on scene search order."));
            }
        }

        private static void AddEntityPathDiagnostics(
            SerializedObject serializedObject,
            RerunPublisherBase publisher,
            List<RerunInspectorDiagnostic> diagnostics)
        {
            var path = RerunInspectorDiagnostics.StringValue(serializedObject, "_entityPath");
            try
            {
                var resolved = publisher.ResolveEntityPathForInspector(
                    path,
                    propName => serializedObject.FindProperty(propName)?.objectReferenceValue,
                    propName => serializedObject.FindProperty(propName)?.intValue ?? 0,
                    out var source);

                var message = source switch
                {
                    RerunEntityPathResolutionSource.Explicit => $"Entity Path: {resolved}",
                    RerunEntityPathResolutionSource.DefaultOnEnable => $"Entity Path: {resolved} (assigned by OnEnable when left empty).",
                    _ => $"Entity Path: {resolved} (derived from resolved target hierarchy).",
                };

                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Info,
                    message));

                if (source != RerunEntityPathResolutionSource.Explicit)
                    return;

                if (string.IsNullOrWhiteSpace(resolved))
                {
                    diagnostics.Add(new RerunInspectorDiagnostic(
                        RerunInspectorDiagnosticSeverity.Warning,
                        "Entity Path is whitespace-only. Runtime emits this literal string instead of falling back to the target hierarchy; clear the field to use the default path."));
                    return;
                }

                var normalized = RerunEntityPath.FromString(resolved).Value;
                if (!string.Equals(normalized, resolved, StringComparison.Ordinal))
                {
                    diagnostics.Add(new RerunInspectorDiagnostic(
                        RerunInspectorDiagnosticSeverity.Info,
                        $"Entity Path contains unnormalized characters or slashes (runtime emits '{resolved}' literally; normalized form is '{normalized}')."));
                }
            }
            catch (Exception ex)
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    string.IsNullOrEmpty(path)
                        ? $"Entity path fallback cannot be previewed: {ex.Message}"
                        : $"Entity Path is invalid: {ex.Message}"));
            }
        }

        internal static bool FollowsManagerRate(SerializedObject serializedObject)
        {
            return RerunInspectorDiagnostics.EnumValue<RerunPublishRateSource>(serializedObject, "_publishRateSource")
                == RerunPublishRateSource.UseManagerDefault;
        }

        /// <summary>
        /// Reads the publish rate from the edited values. Returns false when it follows a Manager that is not clear yet.
        /// </summary>
        internal static bool TryReadPublishRate(SerializedObject serializedObject, out float publishRateHz)
        {
            var publisher = (RerunPublisherBase)serializedObject.targetObject;
            publishRateHz = publisher.LimitPublishRate(
                RerunInspectorDiagnostics.FloatValue(serializedObject, "_publishRateHz"));
            if (!FollowsManagerRate(serializedObject))
                return true;

            var manager = serializedObject.FindProperty("_manager")?.objectReferenceValue as RerunManager;
            if (manager == null)
            {
                var managers = FindSceneManagers();
                if (managers.Length != 1)
                    return false;
                manager = managers[0];
            }

            publishRateHz = publisher.LimitPublishRate(manager.DefaultPublishRateHz);
            return true;
        }

        private static void AddPublishRateDiagnostics(
            SerializedObject serializedObject,
            RerunPublisherBase publisher,
            List<RerunInspectorDiagnostic> diagnostics)
        {
            if (!TryReadPublishRate(serializedObject, out var publishRateHz))
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Info,
                    "Publish Rate: set by the Manager."));
                return;
            }

            if (publishRateHz <= 0f)
            {
                var severity = IsHeavyPublisher(publisher)
                    ? RerunInspectorDiagnosticSeverity.Warning
                    : RerunInspectorDiagnosticSeverity.Info;
                var suffix = IsHeavyPublisher(publisher)
                    ? " Heavy publishers can be expensive every frame."
                    : string.Empty;
                diagnostics.Add(new RerunInspectorDiagnostic(
                    severity,
                    "Publish Rate: every frame." + suffix));
                return;
            }

            diagnostics.Add(new RerunInspectorDiagnostic(
                RerunInspectorDiagnosticSeverity.Info,
                FormattableString.Invariant($"Publish Rate: {publishRateHz:0.###} Hz (~{1000f / publishRateHz:0.#} ms).")));
        }

        private static void AddPublisherSpecificDiagnostics(
            SerializedObject serializedObject,
            RerunPublisherBase publisher,
            List<RerunInspectorDiagnostic> diagnostics)
        {
            switch (publisher)
            {
                case RerunTextLogPublisher:
                    AddTextLogDiagnostics(serializedObject, diagnostics);
                    break;
                case RerunScalarPublisher:
                    AddScalarDiagnostics(serializedObject, diagnostics);
                    break;
                case RerunBoxPublisher:
                    AddTargetFallbackDiagnostic(serializedObject, "_target", "Box Target", diagnostics);
                    break;
                case RerunTransformPublisher poses:
                    AddTargetFallbackDiagnostic(serializedObject, "_target", "Transform Target", diagnostics);
                    RerunPublisherRelationDiagnostics.AddPoseMessages(
                        poses, publisher.ResolveEntityPath(), diagnostics);
                    break;
                case RerunCameraImagePublisher:
                    AddCameraImageDiagnostics(serializedObject, diagnostics);
                    RerunPublisherRelationDiagnostics.AddImageSizeMessage(publisher, diagnostics);
                    break;
                case RerunPinholeCameraPublisher:
                    AddPinholeDiagnostics(serializedObject, diagnostics);
                    RerunPublisherRelationDiagnostics.AddImageSizeMessage(publisher, diagnostics);
                    break;
                case RerunPoints3DPublisher:
                    AddPoints3DDiagnostics(serializedObject, diagnostics);
                    break;
                case RerunPointCloudPublisher:
                    AddPointCloudDiagnostics(serializedObject, diagnostics);
                    break;
                case RerunLaserScanPublisher:
                    AddLaserScanDiagnostics(serializedObject, diagnostics);
                    break;
            }
        }

        private static void AddTextLogDiagnostics(
            SerializedObject serializedObject,
            List<RerunInspectorDiagnostic> diagnostics)
        {
            if (string.IsNullOrWhiteSpace(RerunInspectorDiagnostics.StringValue(serializedObject, "_message")))
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    "Text log Message is blank."));
            }

            var level = RerunInspectorDiagnostics.StringValue(serializedObject, "_level").Trim();
            if (!ValidTextLogLevels.Contains(level))
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    "Text log Level should be INFO, WARN, ERROR, DEBUG, or TRACE."));
            }
        }

        private static void AddScalarDiagnostics(
            SerializedObject serializedObject,
            List<RerunInspectorDiagnostic> diagnostics)
        {
            var source = RerunInspectorDiagnostics.EnumValue<RerunScalarSource>(serializedObject, "_source");
            if (RerunScalarSourceEvaluator.IsTransformSource(source))
                AddTargetFallbackDiagnostic(serializedObject, "_target", "Scalar Target", diagnostics);
        }

        private static void AddCameraImageDiagnostics(
            SerializedObject serializedObject,
            List<RerunInspectorDiagnostic> diagnostics)
        {
            AddPositiveIntDiagnostic(serializedObject, "_width", "Image Width", diagnostics);
            AddPositiveIntDiagnostic(serializedObject, "_height", "Image Height", diagnostics);
            var jpegQuality = RerunInspectorDiagnostics.IntValue(serializedObject, "_jpegQuality");
            if (jpegQuality < 1 || jpegQuality > 100)
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    "JPEG Quality should stay between 1 and 100."));
            }

            var maxEncodedBytes = RerunInspectorDiagnostics.IntValue(serializedObject, "_maxEncodedBytes");
            if (maxEncodedBytes < 0)
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    "Max Encoded Bytes cannot be negative. Use 0 to disable the limit."));
            }
            else if (maxEncodedBytes > 0 && maxEncodedBytes < 16 * 1024)
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    "Max Encoded Bytes is very small and may drop most camera frames."));
            }

            AddCameraFallbackDiagnostic(serializedObject, diagnostics);
        }

        private static void AddPinholeDiagnostics(
            SerializedObject serializedObject,
            List<RerunInspectorDiagnostic> diagnostics)
        {
            AddPositiveIntDiagnostic(serializedObject, "_width", "Pinhole Width", diagnostics);
            AddPositiveIntDiagnostic(serializedObject, "_height", "Pinhole Height", diagnostics);
            AddPositiveFloatDiagnostic(serializedObject, "_imagePlaneDistance", "Image Plane Distance", diagnostics);
            AddPositiveFloatDiagnostic(serializedObject, "_lineWidth", "Line Width", diagnostics);
            AddCameraFallbackDiagnostic(serializedObject, diagnostics);
        }

        private static void AddPoints3DDiagnostics(
            SerializedObject serializedObject,
            List<RerunInspectorDiagnostic> diagnostics)
        {
            AddPositiveIntDiagnostic(serializedObject, "_pointCount", "Point Count", diagnostics);
            AddPositiveFloatDiagnostic(serializedObject, "_cloudRadius", "Cloud Radius", diagnostics);
            AddPositiveFloatDiagnostic(serializedObject, "_pointRadius", "Point Radius", diagnostics);
        }

        private static void AddPointCloudDiagnostics(
            SerializedObject serializedObject,
            List<RerunInspectorDiagnostic> diagnostics)
        {
            var sources = serializedObject.FindProperty("_sources");
            var useChildren = RerunInspectorDiagnostics.BoolValue(serializedObject, "_useChildrenWhenSourcesEmpty");
            if ((sources == null || sources.arraySize == 0) && !useChildren)
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    "Point Cloud Sources is empty and Use Children When Sources Empty is disabled."));
            }

            AddPositiveFloatDiagnostic(serializedObject, "_defaultRadius", "Default Radius", diagnostics);
        }

        private static void AddLaserScanDiagnostics(
            SerializedObject serializedObject,
            List<RerunInspectorDiagnostic> diagnostics)
        {
            if (RerunInspectorDiagnostics.IntValue(serializedObject, "_beamCount") < 2)
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    "Beam Count should be at least 2."));
            }

            if (RerunInspectorDiagnostics.FloatValue(serializedObject, "_angleMaxDegrees") <=
                RerunInspectorDiagnostics.FloatValue(serializedObject, "_angleMinDegrees"))
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    "Angle Max must be greater than Angle Min."));
            }

            if (RerunInspectorDiagnostics.FloatValue(serializedObject, "_rangeMax") <=
                RerunInspectorDiagnostics.FloatValue(serializedObject, "_rangeMin"))
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    "Range Max must be greater than Range Min."));
            }

            if (!RerunInspectorDiagnostics.BoolValue(serializedObject, "_publishPoints") &&
                !RerunInspectorDiagnostics.BoolValue(serializedObject, "_publishLineStrip"))
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    "Publish Points and Publish Line Strip are both disabled, so the scan will emit no geometry."));
            }

            AddPositiveFloatDiagnostic(serializedObject, "_pointRadius", "Point Radius", diagnostics);
        }

        private static void AddCameraFallbackDiagnostic(
            SerializedObject serializedObject,
            List<RerunInspectorDiagnostic> diagnostics)
        {
            var cameraProp = serializedObject.FindProperty("_camera");
            if (cameraProp == null)
                return;

            var camera = cameraProp.objectReferenceValue as Camera;
            if (camera != null)
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Info,
                    $"Camera: assigned {camera.name}."));
                return;
            }

            var mainCamera = Camera.main;
            if (mainCamera != null)
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Info,
                    $"Camera: Camera.main fallback will use {mainCamera.name}."));
                return;
            }

            diagnostics.Add(new RerunInspectorDiagnostic(
                RerunInspectorDiagnosticSeverity.Warning,
                "No Camera is assigned and no MainCamera (Camera.main) exists in the active scene. This publisher will emit no frames until a Camera is assigned or tagged MainCamera."));
        }

        private static void AddTargetFallbackDiagnostic(
            SerializedObject serializedObject,
            string propertyName,
            string label,
            List<RerunInspectorDiagnostic> diagnostics)
        {
            var targetProp = serializedObject.FindProperty(propertyName);
            if (targetProp == null)
                return;

            var target = targetProp.objectReferenceValue as Transform;
            diagnostics.Add(new RerunInspectorDiagnostic(
                RerunInspectorDiagnosticSeverity.Info,
                target != null
                    ? $"{label}: assigned {target.name}."
                    : $"{label}: self transform fallback will be used."));
        }

        private static void AddPositiveIntDiagnostic(
            SerializedObject serializedObject,
            string propertyName,
            string label,
            List<RerunInspectorDiagnostic> diagnostics)
        {
            if (RerunInspectorDiagnostics.IntValue(serializedObject, propertyName) <= 0)
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    $"{label} must be greater than zero."));
            }
        }

        private static void AddPositiveFloatDiagnostic(
            SerializedObject serializedObject,
            string propertyName,
            string label,
            List<RerunInspectorDiagnostic> diagnostics)
        {
            if (RerunInspectorDiagnostics.FloatValue(serializedObject, propertyName) <= 0f)
            {
                diagnostics.Add(new RerunInspectorDiagnostic(
                    RerunInspectorDiagnosticSeverity.Warning,
                    $"{label} must be greater than zero."));
            }
        }

        private static bool IsHeavyPublisher(RerunPublisherBase publisher)
        {
            return publisher is RerunCameraImagePublisher ||
                   publisher is RerunPointCloudPublisher ||
                   publisher is RerunLaserScanPublisher;
        }

        private static RerunManager[] FindSceneManagers()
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
