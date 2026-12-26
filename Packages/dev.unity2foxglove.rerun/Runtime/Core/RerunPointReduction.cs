// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core
// Purpose: Thins out large point clouds before they are encoded.

using System;
using System.Collections.Generic;
using Unity.RerunSDK.Encoding;

namespace Unity.RerunSDK.Core
{
    internal sealed class RerunPointReduction
    {
        private readonly HashSet<(long, long, long)> _cells = new HashSet<(long, long, long)>();

        /// <summary>
        /// Moves the points to keep to the start of the array and returns their number. Voxels keep their first point;
        /// points without a finite position are in no voxel. The limit then takes evenly spaced points. 0 = off.
        /// </summary>
        internal int Reduce(RerunPoint3D[] points, int count, float voxelSize, int maxPoints)
        {
            if (voxelSize > 0f)
                count = KeepOnePointPerVoxel(points, count, voxelSize);
            if (maxPoints <= 0 || count <= maxPoints)
                return count;

            for (var i = 1; i < maxPoints; i++)
                points[i] = points[(int)((long)i * (count - 1) / (maxPoints - 1))];
            return maxPoints;
        }

        private int KeepOnePointPerVoxel(RerunPoint3D[] points, int count, float voxelSize)
        {
            _cells.Clear();
            var kept = 0;
            for (var i = 0; i < count; i++)
            {
                var position = points[i].Position;
                if (float.IsNaN(position.X + position.Y + position.Z) || float.IsInfinity(position.X)
                    || float.IsInfinity(position.Y) || float.IsInfinity(position.Z))
                    continue;
                if (_cells.Add((Cell(position.X, voxelSize), Cell(position.Y, voxelSize), Cell(position.Z, voxelSize))))
                    points[kept++] = points[i];
            }
            return kept;
        }

        private static long Cell(float value, float voxelSize) => (long)Math.Floor((double)value / voxelSize);
    }
}
