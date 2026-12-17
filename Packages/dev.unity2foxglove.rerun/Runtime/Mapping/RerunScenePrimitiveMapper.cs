// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Numerics;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Msg = global::Foxglove;
using Result = Unity.FoxgloveSDK.Components.FoxRunTransportPublishResult;

namespace Unity.FoxgloveSDK.Rerun
{
    internal static class RerunScenePrimitiveMapper
    {
        private sealed class Geometry
        {
            internal Geometry(string id, string frameId, string path)
            {
                Id = id;
                FrameId = frameId;
                Path = path;
            }

            internal readonly string Id;
            internal readonly string FrameId;
            internal readonly string Path;
            internal readonly List<RerunBox3D> Boxes = new List<RerunBox3D>();
            internal readonly List<RerunLineStrip3D> Lines = new List<RerunLineStrip3D>();
        }

        internal static Result Write(RerunOutputSession output, Msg.SceneUpdate scene,
            string topic, RerunTimelineSnapshot time, long budget, bool unityLeftHanded,
            Dictionary<(string Topic, string EntityId), string> entityFrames)
        {
            if (scene.Deletions.Count != 0 || scene.Entities.Count == 0)
                return Result.Rejected("SceneUpdate requires geometry and does not support deletions.");

            var shapes = new List<Geometry>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entity in scene.Entities)
            {
                if (string.IsNullOrWhiteSpace(entity.Id) || string.IsNullOrWhiteSpace(entity.FrameId)
                    || entity.Cubes.Count + entity.Lines.Count == 0 || entity.Arrows.Count > 0
                    || entity.Spheres.Count > 0 || entity.Cylinders.Count > 0 || entity.Triangles.Count > 0
                    || entity.Texts.Count > 0 || entity.Models.Count > 0
                    || entity.Lifetime != null && (entity.Lifetime.Seconds != 0 || entity.Lifetime.Nanos != 0))
                    return Result.Rejected("Unsupported scene primitive, lifetime or missing frame or entity ID.");

                if (!entity.FrameLocked)
                    return Result.Rejected("Rerun scene geometry requires frame_locked=true to follow its frame.");

                if (!ids.Add(entity.Id))
                    return Result.Rejected("Duplicate scene entity in one update.");
                var path = RerunSensorMapper.SensorPath(entity.FrameId, "scene", topic)
                    + "/" + RerunIngressMapper.FrameSegment(entity.Id);
                var geometry = new Geometry(entity.Id, entity.FrameId, path);
                shapes.Add(geometry);
                budget -= 64L * entity.Cubes.Count;
                if (budget < 0)
                    return Result.Rejected("Scene boxes exceed the Rerun queue budget.");
                foreach (var cube in entity.Cubes)
                {
                    var size = cube.Size;
                    if (size == null || !Positive(size.X) || !Positive(size.Y) || !Positive(size.Z)
                        || !TryPose(cube.Pose, unityLeftHanded, out var center, out var rotation)
                        || !TryColor(cube.Color, out var rgba))
                        return Result.Rejected("Box requires a finite pose, positive size and valid RGBA.");
                    geometry.Boxes.Add(new RerunBox3D(new RerunVec3(center.X, center.Y, center.Z),
                        unityLeftHanded
                            ? new RerunVec3((float)size.X / 2, (float)size.Y / 2, (float)size.Z / 2)
                            : new RerunVec3((float)size.Y / 2, (float)size.Z / 2, (float)size.X / 2),
                        new RerunQuat(rotation.X, rotation.Y, rotation.Z, rotation.W), rgba));
                }
                foreach (var line in entity.Lines)
                {
                    budget -= 32L + line.Points.Count * 12L;
                    if (budget < 0 || line.Type != Msg.LinePrimitive.Types.Type.LineStrip || line.Points.Count < 2
                        || line.Colors.Count != 0 || line.Indices.Count != 0
                        || !TryPose(line.Pose, unityLeftHanded, out var origin, out var rotation)
                        || !TryColor(line.Color, out var rgba))
                        return Result.Rejected("Expected an unindexed single-color line strip within budget.");
                    var vertices = new RerunVec3[line.Points.Count];
                    for (var i = 0; i < vertices.Length; i++)
                    {
                        var point = line.Points[i];
                        var local = Position(point.X, point.Y, point.Z, unityLeftHanded);
                        var world = Vector3.Transform(local, rotation) + origin;
                        if (!Finite(world))
                            return Result.Rejected("Line contains a non-finite vertex.");
                        vertices[i] = new RerunVec3(world.X, world.Y, world.Z);
                    }
                    geometry.Lines.Add(new RerunLineStrip3D(vertices, rgba));
                }
            }

            lock (entityFrames)
            {
                foreach (var g in shapes)
                {
                    if (entityFrames.TryGetValue((topic, g.Id), out var frame)
                        && !string.Equals(frame, g.FrameId, StringComparison.Ordinal))
                        return Result.Rejected("Scene entity " + g.Id + " must keep frame " + frame
                            + " on this topic. Use a new entity ID for another frame.");
                }
                foreach (var g in shapes)
                {
                    var boxes = output.WriteBoxes3D(g.Path + "/boxes", g.Boxes, time);
                    if (boxes)
                        entityFrames[(topic, g.Id)] = g.FrameId;
                    if (!boxes || !output.WriteLineStrips3D(g.Path + "/lines", g.Lines, time))
                        return RerunSensorMapper.Enqueued(output, false);
                }
            }
            return Result.Accepted();
        }

        private static Vector3 Position(double x, double y, double z, bool unityLeftHanded)
            => unityLeftHanded ? new Vector3((float)x, (float)y, (float)-z)
                : new Vector3((float)-y, (float)z, (float)-x);

        private static bool TryPose(Msg.Pose pose, bool unityLeftHanded, out Vector3 translation, out Quaternion rotation)
        {
            var p = pose?.Position;
            var q = pose?.Orientation;
            translation = p == null ? default : Position(p.X, p.Y, p.Z, unityLeftHanded);
            rotation = q == null ? Quaternion.Identity
                : unityLeftHanded ? new Quaternion((float)-q.X, (float)-q.Y, (float)q.Z, (float)q.W)
                : new Quaternion((float)-q.Y, (float)q.Z, (float)-q.X, (float)q.W);
            return Finite(translation) && Math.Abs(rotation.LengthSquared() - 1) < 0.001f;
        }

        private static bool Positive(double value) => (float)value / 2 > 0 && value <= float.MaxValue;

        private static bool Finite(Vector3 v)
            => RerunSensorMapper.Finite(v.X) && RerunSensorMapper.Finite(v.Y) && RerunSensorMapper.Finite(v.Z);

        private static bool TryColor(Msg.Color color, out uint rgba)
        {
            rgba = 0xffffffff;
            if (color == null)
                return true;
            if (!Channel(color.R) || !Channel(color.G) || !Channel(color.B) || !Channel(color.A))
                return false;
            rgba = ByteValue(color.R) << 24 | ByteValue(color.G) << 16 | ByteValue(color.B) << 8 | ByteValue(color.A);
            return true;
        }

        private static bool Channel(double value) => value >= 0 && value <= 1;
        private static uint ByteValue(double value) => (uint)(value * 255 + 0.5);
    }
}
