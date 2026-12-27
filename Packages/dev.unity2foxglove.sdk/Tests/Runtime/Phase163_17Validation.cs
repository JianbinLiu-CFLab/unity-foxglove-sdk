// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-17 validation for point-cloud, LaserScan, and geometry payload fixes.

using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity.FoxgloveSDK.Util;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_17Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-17: Point Cloud, LaserScan, and Geometry Payloads ===");
            _passed = 0;

            PointCloudQoSReductionPreservesAbsoluteTimeLayout();
            ScanReferenceMotionCompensationHonorsReferenceTime();

            Console.WriteLine($"Phase 163-17: {_passed} checks passed.");
        }

        private static void PointCloudQoSReductionPreservesAbsoluteTimeLayout()
        {
            var frame = new PointCloudFrame
            {
                UnixNs = 123UL,
                FrameId = "os_lidar",
                EmitAbsoluteTimeNs = true
            };
            frame.Points.Add(new PointCloudPoint(0f, 0f, 0f) { TimeOffsetSeconds = 0.00f });
            frame.Points.Add(new PointCloudPoint(1f, 0f, 0f) { TimeOffsetSeconds = 0.01f });
            frame.Points.Add(new PointCloudPoint(2f, 0f, 0f) { TimeOffsetSeconds = 0.02f });

            var reducer = new PointCloudQoSReducer();
            var reduced = reducer.PrepareFrameForQoS(
                frame,
                456UL,
                "fallback",
                maxPoints: 2,
                maxPackedBytes: 0,
                PointCloudSamplingMode.FirstPoints,
                voxelSizeMeters: 0f,
                logQosDrops: false,
                out var layout);

            Check(reduced != null && reduced.EmitAbsoluteTimeNs,
                "163-17A-1: QoS-reduced point-cloud frames preserve EmitAbsoluteTimeNs");
            Check(layout != null && layout.HasAbsoluteTime && layout.Fields.Any(field => field.Name == "t"),
                "163-17A-2: QoS-reduced point-cloud packed layout keeps the absolute-time t field");
        }

        private static void ScanReferenceMotionCompensationHonorsReferenceTime()
        {
            var points = new[]
            {
                new VirtualLidarPointData
                {
                    X = 1f,
                    Y = 0f,
                    Z = 0f,
                    TimeOffsetSeconds = 0f,
                    IsValid = 1,
                    HasAcquisitionFrame = 1
                },
                new VirtualLidarPointData
                {
                    X = 2f,
                    Y = 0f,
                    Z = 0f,
                    TimeOffsetSeconds = 1f,
                    IsValid = 1,
                    HasAcquisitionFrame = 1
                }
            };
            var request = new PointCloudMotionCompensationRequest(
                "/deskewed",
                PointCloudMotionCompensationReferenceTime.ScanEnd,
                PointCloudMotionCompensationInputConvention.ScanReferenceSensorFrame,
                Array.Empty<SensorMotionPoseSample>());

            Check(PointCloudMotionCompensator.TryCompensateVirtualLidar(
                    points,
                    points.Length,
                    1_000_000_000UL,
                    request,
                    out var result,
                    out var error),
                "163-17D-1: scan-reference motion compensation succeeds without pose history: " + error);
            Check(result.ReferenceUnixNs == 2_000_000_000UL,
                "163-17D-2: scan-reference motion compensation uses the requested reference time");
            Check(result.Points[1].X == 2f
                  && result.Points[1].TimeOffsetSeconds == 0f
                  && result.Points[1].HasAcquisitionFrame == 0,
                "163-17D-3: scan-reference motion compensation preserves closed XYZ and clears rolling-time metadata");
        }

        private static bool TakesPendingFrameBeforeDracoStop(string onDisable)
        {
            var method = (MethodDeclarationSyntax)SyntaxFactory.ParseMemberDeclaration(onDisable);
            var take = SyntaxFactory.ParseStatement("_pendingFrameSlot.Take();");
            var stop = SyntaxFactory.ParseStatement("_dracoEncodePipeline?.Stop(clearCompleted: true);");
            var statements = method.Body.Statements;
            var first = statements.FirstOrDefault(node => SyntaxFactory.AreEquivalent(node, take));
            var second = statements.FirstOrDefault(node => SyntaxFactory.AreEquivalent(node, stop));
            return first != null && second != null && first.Span.End < second.SpanStart;
        }

        private static void Check(bool condition, string name)
        {
            if (!condition)
                throw new InvalidOperationException(name);

            _passed++;
            Console.WriteLine("[PASS] " + name);
        }
    }
}
