// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Rrd/Query
// Purpose: Hands out the results of a query in parts.

#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;

namespace Unity.RerunSDK.IO.Rrd
{
    /// <summary>How much one call of RrdQuery.Next may read and return. It always gets ahead by one chunk or one result.</summary>
    internal sealed class RrdQueryLimits
    {
        /// <summary>Bytes of the chunks that are read from the file.</summary>
        internal long MaximumScannedBytes { get; set; } = 64L * 1024 * 1024;

        internal int MaximumResults { get; set; } = 10_000;

        /// <summary>Bytes of the values in the results.</summary>
        internal long MaximumResultBytes { get; set; } = 64L * 1024 * 1024;
    }

    /// <summary>The results of one call.</summary>
    internal sealed class RrdQueryPart<T>
    {
        internal RrdQueryPart(IReadOnlyList<T> results, bool isComplete, long scannedBytes)
        {
            Results = results;
            IsComplete = isComplete;
            ScannedBytes = scannedBytes;
        }

        internal IReadOnlyList<T> Results { get; }

        /// <summary>False if the query stopped at a limit. Call Next again for the rest.</summary>
        internal bool IsComplete { get; }

        internal long ScannedBytes { get; }
    }

    /// <summary>A search announces every chunk before it reads it, and every result with its size.</summary>
    internal readonly struct RrdQueryStep<T>
    {
        private RrdQueryStep(bool isResult, T result, long bytes)
        {
            IsResult = isResult;
            Result = result;
            Bytes = bytes;
        }

        internal bool IsResult { get; }
        internal T Result { get; }
        internal long Bytes { get; }

        internal static RrdQueryStep<T> Read(long bytes) => new RrdQueryStep<T>(false, default!, bytes);
        internal static RrdQueryStep<T> Found(T result, long bytes) => new RrdQueryStep<T>(true, result, bytes);
    }

    /// <summary>A query that keeps its place between calls. Not thread-safe.</summary>
    internal sealed class RrdQuery<T>
    {
        private readonly IEnumerator<RrdQueryStep<T>> _steps;
        private List<T> _results = new List<T>();
        private long _resultBytes;
        private bool _hasStep;
        private bool _isRunning;

        internal RrdQuery(IEnumerable<RrdQueryStep<T>> steps) => _steps = steps.GetEnumerator();

        /// <summary>
        /// Returns the next results. If it is cancelled, the results found so far are part of the next call. After a chunk
        /// could not be read, the query cannot continue.
        /// </summary>
        internal RrdQueryPart<T> Next(RrdQueryLimits? limits = null, CancellationToken token = default)
        {
            if (_isRunning) throw new InvalidOperationException("The query failed. Start a new one.");
            limits ??= new RrdQueryLimits();
            var scannedBytes = 0L;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                if (!_hasStep)
                {
                    _isRunning = true;
                    _hasStep = _steps.MoveNext();
                    _isRunning = false;
                    if (!_hasStep) return PartOf(true, scannedBytes);
                }

                var step = _steps.Current;
                if (step.IsResult)
                {
                    if (_results.Count > 0 && (_results.Count >= limits.MaximumResults || step.Bytes > limits.MaximumResultBytes - _resultBytes))
                        return PartOf(false, scannedBytes);
                    _results.Add(step.Result);
                    _resultBytes += step.Bytes;
                }
                else
                {
                    if (scannedBytes > 0 && step.Bytes > limits.MaximumScannedBytes - scannedBytes) return PartOf(false, scannedBytes);
                    scannedBytes += step.Bytes;
                }
                _hasStep = false;
            }
        }

        private RrdQueryPart<T> PartOf(bool isComplete, long scannedBytes)
        {
            var part = new RrdQueryPart<T>(_results, isComplete, scannedBytes);
            _results = new List<T>();
            _resultBytes = 0;
            return part;
        }
    }
}
