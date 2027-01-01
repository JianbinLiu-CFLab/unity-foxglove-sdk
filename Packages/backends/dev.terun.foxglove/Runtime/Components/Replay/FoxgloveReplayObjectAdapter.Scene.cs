// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Replay
// Purpose: Frame transform and scene primitive application for FoxgloveReplayObjectAdapter.

using System.Collections;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using UnityEngine;

namespace Unity.FoxgloveSDK.Components
{
    public partial class FoxgloveReplayObjectAdapter
    {
        // ── Frame transforms ──

        /// <summary>True when coordinate conversion is needed (RightHand mode).</summary>
        private bool ShouldConvert =>
            _manager != null && _manager.ActiveInputCoordinateMode == CoordinateMode.RightHand;

        private void HandleFrameTransform(JObject message, ReplayMessageContext context)
        {
            if (message["transforms"] is JArray transforms)
            {
                foreach (var item in transforms)
                    if (item is JObject tf)
                        ApplyFrameTransform(tf, context);
                return;
            }

            ApplyFrameTransform(message, context);
        }

        private void HandleFrameTransform(object message, ReplayMessageContext context)
        {
            var transforms = ReplayPoseReader.GetPropertyValue(message, "Transforms") as IEnumerable;
            if (transforms != null)
            {
                foreach (var item in transforms)
                    ApplyFrameTransform(item, context);
                return;
            }

            ApplyFrameTransform(message, context);
        }

        private void ApplyFrameTransform(JObject tf, ReplayMessageContext context)
        {
            if (!ReplayPoseReader.TryReadFramePose(tf, out var childFrameId, out var pose))
                return;

            var target = ResolveFrame(childFrameId);
            if (target == null) return;

            ApplyOwnedPose(
                target,
                context,
                ReplayChannelBehavior.FrameTransformPose,
                pose,
                "frame-transform",
                childFrameId);
        }

        private void ApplyFrameTransform(object tf, ReplayMessageContext context)
        {
            if (!ReplayPoseReader.TryReadFramePose(tf, out var childFrameId, out var pose))
                return;

            var target = ResolveFrame(childFrameId);
            if (target == null) return;

            ApplyOwnedPose(
                target,
                context,
                ReplayChannelBehavior.FrameTransformPose,
                pose,
                "frame-transform",
                childFrameId);
        }

        /// <summary>
        /// Looks up a frame by ID. Checks the cache first, then auto-lookup
        /// via <c>GameObject.Find</c>. Logs a warning on first miss.
        /// </summary>
        private Transform ResolveFrame(string childFrameId)
        {
            if (_frameCache.TryGetValue(childFrameId, out var target))
            {
                if (target != null)
                    return target;

                _frameCache.Remove(childFrameId);
            }

            if (_autoLookup && !_missedFrames.Contains(childFrameId))
            {
                var go = GameObject.Find(childFrameId);
                if (go != null)
                {
                    var t = go.transform;
                    _frameCache[childFrameId] = t;
                    return t;
                }

                _missedFrames.Add(childFrameId);
            }

            if (_warnedFrames.Add(childFrameId))
                Debug.LogWarning($"[Foxglove Replay] No Transform found for frame_id '{childFrameId}'. Add a FrameMapping override or place a GameObject with this name in the scene.");

            return null;
        }

        // ── Scene updates ──

        private void HandleSceneUpdate(JObject scene, ReplayMessageContext context)
        {
            var entities = scene["entities"] as JArray;
            if (entities == null) return;

            foreach (var ent in entities)
            {
                var entity = ent as JObject;
                if (entity == null) continue;

                var entityId = (string)entity["id"];
                if (entityId == null) continue;

                var target = ResolveEntity(entityId);
                if (target == null) continue;

                var cubes = entity["cubes"] as JArray;
                if (cubes != null && cubes.Count > 0)
                    ApplyCubePrimitive(cubes[0] as JObject, target, context, entityId);

                var models = entity["models"] as JArray;
                if (models != null && models.Count > 0)
                    ApplyModelPrimitive(models[0] as JObject, target, context, entityId);
            }
        }

        private void HandleSceneUpdate(object scene, ReplayMessageContext context)
        {
            if (scene == null) return;

            var entities = ReplayPoseReader.GetPropertyValue(scene, "Entities") as IEnumerable;
            if (entities == null) return;

            foreach (var entity in entities)
            {
                var entityId = ReplayPoseReader.GetStringProperty(entity, "Id");
                if (string.IsNullOrEmpty(entityId)) continue;

                var target = ResolveEntity(entityId);
                if (target == null) continue;

                var cube = ReplayPoseReader.GetFirstItem(ReplayPoseReader.GetPropertyValue(entity, "Cubes"));
                if (cube != null)
                    ApplyCubePrimitive(cube, target, context, entityId);

                var model = ReplayPoseReader.GetFirstItem(ReplayPoseReader.GetPropertyValue(entity, "Models"));
                if (model != null)
                    ApplyModelPrimitive(model, target, context, entityId);
            }
        }

        /// <summary>
        /// Looks up an entity by ID. Checks the cache first, then auto-lookup
        /// via <c>GameObject.Find</c>. Logs a warning on first miss.
        /// </summary>
        private Transform ResolveEntity(string entityId)
        {
            if (_entityCache.TryGetValue(entityId, out var target))
            {
                if (target != null)
                    return target;

                _entityCache.Remove(entityId);
            }

            if (_autoLookup && !_missedEntities.Contains(entityId))
            {
                var go = GameObject.Find(entityId);
                if (go != null)
                {
                    var t = go.transform;
                    _entityCache[entityId] = t;
                    return t;
                }

                _missedEntities.Add(entityId);
            }

            if (_warnedEntities.Add(entityId))
                Debug.LogWarning($"[Foxglove Replay] No Transform found for entity_id '{entityId}'. Add an EntityMapping override or place a GameObject with this name in the scene.");

            return null;
        }

        // ── Primitive helpers ──

        private void ApplyCubePrimitive(JObject cube, Transform target, ReplayMessageContext context, string entityId)
        {
            ApplyPrimitive(cube, target, context, entityId, "size", isModel: false);
        }

        private void ApplyCubePrimitive(object cube, Transform target, ReplayMessageContext context, string entityId)
        {
            if (cube == null) return;
            ApplyPrimitive(
                ReplayPoseReader.GetPropertyValue(cube, "Pose"),
                ReplayPoseReader.GetPropertyValue(cube, "Size"),
                ReplayPoseReader.GetPropertyValue(cube, "Color"),
                target,
                context,
                entityId);
        }

        private void ApplyModelPrimitive(JObject model, Transform target, ReplayMessageContext context, string entityId)
        {
            ApplyPrimitive(model, target, context, entityId, "scale", isModel: true);
        }

        private void ApplyModelPrimitive(object model, Transform target, ReplayMessageContext context, string entityId)
        {
            if (model == null) return;
            ApplyPrimitive(
                ReplayPoseReader.GetPropertyValue(model, "Pose"),
                ReplayPoseReader.GetPropertyValue(model, "Scale"),
                ReplayPoseReader.GetPropertyValue(model, "OverrideColor") is true ? ReplayPoseReader.GetPropertyValue(model, "Color") : null,
                target,
                context,
                entityId,
                isModel: true);
        }

        private void ApplyPrimitive(
            JObject primitive,
            Transform target,
            ReplayMessageContext context,
            string entityId,
            string sizeKey,
            bool isModel)
        {
            if (primitive == null) return;

            if (ReplayPoseReader.TryReadPrimitivePose(primitive["pose"] as JObject, out var pose))
                ApplyOwnedPose(target, context, ReplayChannelBehavior.ScenePrimitivePose, pose, "scene", entityId);

            ApplySceneVisuals(primitive, target, sizeKey, isModel);
        }

        private void ApplyPrimitive(
            object pose,
            object scale,
            object color,
            Transform target,
            ReplayMessageContext context,
            string entityId,
            bool isModel = false)
        {
            if (ReplayPoseReader.TryReadPrimitivePose(pose, out var poseSample))
                ApplyOwnedPose(target, context, ReplayChannelBehavior.ScenePrimitivePose, poseSample, "scene", entityId);

            ApplySceneVisuals(scale, color, target, isModel);
        }

        private void ApplyOwnedPose(
            Transform target,
            ReplayMessageContext context,
            ReplayChannelBehavior behavior,
            ReplayPoseSample pose,
            string source,
            string id)
        {
            var transformKey = target.GetInstanceID();
            _transformByPoseKey[transformKey] = target;
            var decision = _poseArbiter.OfferPose(transformKey, context.ChannelId, behavior, context.LogTimeNs, pose);
            if (decision.Kind == ReplayPoseOwnershipDecisionKind.Apply)
            {
                ApplyPoseSample(target, decision.Pose);
                TracePoseWrite(source, context, id, target);
            }
            else if (decision.ShouldReportContention)
            {
                Debug.Log(
                    $"[Foxglove Replay] Pose ownership contention skipped for '{target.name}'. " +
                    $"ownerChannel={decision.OwnerChannelId}, skippedChannel={context.ChannelId}, " +
                    $"source={source}, topic='{context.Topic}', schema='{context.SchemaName}'.");
            }
        }

        private void ApplyPoseSample(Transform target, ReplayPoseSample pose)
        {
            var shouldConvert = ShouldConvert;
            if (pose.HasPosition)
            {
                var fp = new Vector3(pose.PositionX, pose.PositionY, pose.PositionZ);
                target.localPosition = shouldConvert ? CoordinateConverter.FoxgloveToUnityPosition(fp) : fp;
            }

            if (pose.HasRotation)
            {
                var fr = new Quaternion(pose.RotationX, pose.RotationY, pose.RotationZ, pose.RotationW);
                target.localRotation = shouldConvert ? CoordinateConverter.FoxgloveToUnityRotation(fr) : fr;
            }
        }

        private void ApplySceneVisuals(JObject primitive, Transform target, string sizeKey, bool isModel)
        {
            if (primitive[sizeKey] is JObject scale
                && scale["x"] is { Type: JTokenType.Integer or JTokenType.Float } x
                && scale["y"] is { Type: JTokenType.Integer or JTokenType.Float } y
                && scale["z"] is { Type: JTokenType.Integer or JTokenType.Float } z)
                target.localScale = new Vector3((float)x, (float)y, (float)z);

            var useColor = !isModel || primitive["override_color"] is JValue { Value: true };
            Color? tint = useColor && primitive["color"] is JObject color
                ? new Color(ReplayPoseReader.ReadJsonFloat(color, "r", 0f), ReplayPoseReader.ReadJsonFloat(color, "g", 0f),
                    ReplayPoseReader.ReadJsonFloat(color, "b", 0f), ReplayPoseReader.ReadJsonFloat(color, "a", 1f))
                : null;
            ApplySceneColor(target, tint, isModel);
        }

        private void ApplySceneVisuals(object scale, object color, Transform target, bool isModel)
        {
            if (scale != null)
                target.localScale = ReplayPoseReader.ToUnityVector(scale);

            Color? tint = color != null
                ? new Color(ReplayPoseReader.GetFloatProperty(color, "R"), ReplayPoseReader.GetFloatProperty(color, "G"),
                    ReplayPoseReader.GetFloatProperty(color, "B"), ReplayPoseReader.GetFloatProperty(color, "A"))
                : null;
            ApplySceneColor(target, tint, isModel);
        }

        private void ApplySceneColor(Transform target, Color? color, bool isModel)
        {
            if (!color.HasValue && (!isModel || _modelColorOverrides.Count == 0))
                return;

            var renderer = ResolveRenderer(target);
            if (renderer == null) return;
            if (!isModel || !color.HasValue)
            {
                if (_modelColorOverrides.Remove(renderer, out var previousOverride))
                    previousOverride.Restore(renderer, _propBlock);
                if (!color.HasValue)
                    return;
            }

            _propBlock ??= new MaterialPropertyBlock();
            renderer.GetPropertyBlock(_propBlock);
            if (!isModel)
            {
                ReplayModelColorOverride.ApplyBlockColor(renderer, _propBlock, color.Value);
                return;
            }

            if (!_modelColorOverrides.TryGetValue(renderer, out var modelOverride))
            {
                modelOverride = ReplayModelColorOverride.Begin(renderer, _propBlock);
                if (modelOverride == null)
                    return;
                _modelColorOverrides.Add(renderer, modelOverride);
            }
            modelOverride.Apply(renderer, _propBlock, color.Value);
        }

        private Renderer ResolveRenderer(Transform target)
        {
            var key = target.GetInstanceID();
            if (_rendererCache.TryGetValue(key, out var cached))
            {
                if (cached != null)
                    return cached;
                _rendererCache.Remove(key);
            }

            if (!target.TryGetComponent<Renderer>(out var renderer))
                return null;

            _rendererCache[key] = renderer;
            return renderer;
        }

        private void TracePoseWrite(string source, ReplayMessageContext context, string id, Transform target)
        {
            if (!ReplayPoseTraceEnabled || target == null) return;
            Debug.Log($"[Foxglove Replay Pose Trace] source={source} channel={context.ChannelId} id={id} target={target.name} localPosition={target.localPosition} localRotation={target.localRotation}");
        }

        private void TracePoseWrite(string source, ReplayBatchContext context, string id, Transform target)
        {
            if (!ReplayPoseTraceEnabled || target == null) return;
            Debug.Log($"[Foxglove Replay Pose Trace] source={source} batchSource={context.Source} id={id} target={target.name} localPosition={target.localPosition} localRotation={target.localRotation}");
        }
    }
}
