// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder
// Purpose: Cross-platform host metrics input (CPU, memory, disk) with zero extra dependencies.

using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Terun.Recorder
{
    /// <summary>Periodically samples CPU, memory, and disk metrics once per tick with one shared timestamp.</summary>
    public sealed class HostMetricsInput : IRecorderInput
    {
        private readonly TimeSpan _interval;
        private readonly Func<long> _clockNs;
        private readonly string _diskPath;
        private readonly object _gate = new object();
        private readonly object _sampleLock = new object();

        private Timer _timer;
        private Action<RecorderSample> _emit;
        private volatile bool _stopped;
        private bool _hasPrevProcStat;
        private ulong _prevTotalCpu;
        private ulong _prevIdleCpu;
        private DateTime _prevWallUtc;
        private TimeSpan _prevProcTime;

        public HostMetricsInput(
            TimeSpan interval,
            Func<long> clockNs = null,
            string diskPath = null)
        {
            if (interval <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(interval));
            _interval = interval;
            _clockNs = clockNs ?? DefaultUnixTimestampNs;
            _diskPath = ResolveDiskPath(diskPath);
        }

        public string Name => "host-metrics";

        public void Start(Action<RecorderSample> emit)
        {
            if (emit == null)
                throw new ArgumentNullException(nameof(emit));

            lock (_gate)
            {
                if (_timer != null)
                    return;
                _emit = emit;
                _stopped = false;
            }

            SampleOnce();

            lock (_gate)
            {
                if (_stopped || _timer != null)
                    return;
                _timer = new Timer(_ => TrySampleFromTimer(), null, _interval, _interval);
            }
        }

        public void Stop()
        {
            Timer timer;
            lock (_gate)
            {
                _stopped = true;
                timer = _timer;
                _timer = null;
            }

            if (timer != null)
            {
                using var wait = new ManualResetEvent(false);
                if (timer.Dispose(wait))
                    wait.WaitOne(5_000);
            }

            // Ensure any in-flight SampleOnce() completes before Stop() returns.
            lock (_sampleLock) { }
        }

        public void Dispose() => Stop();

        /// <summary>Captures a single snapshot and emits all metrics using the same timestamp.</summary>
        public void SampleOnce()
        {
            lock (_sampleLock)
                SampleOnceCore();
        }

        private void TrySampleFromTimer()
        {
            if (_stopped || !Monitor.TryEnter(_sampleLock))
                return;
            try
            {
                SampleOnceCore();
            }
            finally
            {
                Monitor.Exit(_sampleLock);
            }
        }

        private void SampleOnceCore()
        {
            Action<RecorderSample> emit;
            lock (_gate)
            {
                if (_stopped || _emit == null)
                    return;
                emit = _emit;
            }

            var timestampNs = _clockNs();
            var cpuPercent = SampleCpuPercent();
            var (memUsedBytes, memTotalBytes) = SampleMemoryBytes();
            var (diskUsedRatio, diskFreeBytes) = SampleDisk();

            emit(RecorderSample.CreateScalar("/host/cpu_percent", cpuPercent, timestampNs));
            emit(RecorderSample.CreateScalar("/host/memory_used_bytes", memUsedBytes, timestampNs));
            emit(RecorderSample.CreateScalar("/host/memory_total_bytes", memTotalBytes, timestampNs));
            emit(RecorderSample.CreateScalar("/host/disk_used_ratio", diskUsedRatio, timestampNs));
            emit(RecorderSample.CreateScalar("/host/disk_free_bytes", diskFreeBytes, timestampNs));

            var memMiB = memUsedBytes / (1024.0 * 1024.0);
            emit(RecorderSample.CreateText(
                "/host/heartbeat",
                $"host={Environment.MachineName} cpu={cpuPercent.ToString("F1", CultureInfo.InvariantCulture)}% mem={memMiB.ToString("F1", CultureInfo.InvariantCulture)}MiB disk={diskUsedRatio.ToString("P1", CultureInfo.InvariantCulture)}",
                "INFO",
                timestampNs));
        }

        internal static long DefaultUnixTimestampNs()
        {
            var now = DateTimeOffset.UtcNow;
            return now.ToUnixTimeMilliseconds() * 1_000_000L
                   + (now.Ticks % TimeSpan.TicksPerMillisecond) * 100L;
        }

        private double SampleCpuPercent()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) && TryReadLinuxProcStat(out var total, out var idle))
            {
                if (_hasPrevProcStat && total > _prevTotalCpu)
                {
                    var dTotal = total - _prevTotalCpu;
                    var dIdle = idle >= _prevIdleCpu ? idle - _prevIdleCpu : 0UL;
                    _prevTotalCpu = total;
                    _prevIdleCpu = idle;
                    var busy = dTotal >= dIdle ? dTotal - dIdle : 0UL;
                    return Math.Clamp(100.0 * busy / dTotal, 0.0, 100.0);
                }

                _prevTotalCpu = total;
                _prevIdleCpu = idle;
                _hasPrevProcStat = true;
                return 0.0;
            }

            // Cross-platform fallback measuring current process CPU share.
            var now = DateTime.UtcNow;
            TimeSpan procTime;
            using (var proc = System.Diagnostics.Process.GetCurrentProcess())
                procTime = proc.TotalProcessorTime;

            if (_prevWallUtc != default && now > _prevWallUtc)
            {
                var elapsedMs = (now - _prevWallUtc).TotalMilliseconds;
                var cpuMs = (procTime - _prevProcTime).TotalMilliseconds;
                _prevWallUtc = now;
                _prevProcTime = procTime;
                return Math.Clamp(100.0 * cpuMs / (elapsedMs * Math.Max(1, Environment.ProcessorCount)), 0.0, 100.0);
            }

            _prevWallUtc = now;
            _prevProcTime = procTime;
            return 0.0;
        }

        private static bool TryReadLinuxProcStat(out ulong total, out ulong idle)
        {
            total = 0;
            idle = 0;
            try
            {
                using var reader = new StreamReader("/proc/stat");
                var line = reader.ReadLine();
                if (string.IsNullOrEmpty(line) || !line.StartsWith("cpu ", StringComparison.Ordinal))
                    return false;

                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 5)
                    return false;

                for (var i = 1; i < parts.Length; i++)
                {
                    if (!ulong.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var val))
                        return false;
                    total += val;
                    if (i == 4 || i == 5)
                        idle += val;
                }
                return total > 0;
            }
            catch
            {
                return false;
            }
        }

        private static (double UsedBytes, double TotalBytes) SampleMemoryBytes()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) && TryReadLinuxMemInfo(out var used, out var total))
                return (used, total);

            var gcInfo = GC.GetGCMemoryInfo();
            var fallbackTotal = gcInfo.TotalAvailableMemoryBytes > 0 ? (double)gcInfo.TotalAvailableMemoryBytes : 0.0;
            var fallbackUsed = (double)Environment.WorkingSet;
            return (fallbackUsed, fallbackTotal);
        }

        private static bool TryReadLinuxMemInfo(out double usedBytes, out double totalBytes)
        {
            usedBytes = 0;
            totalBytes = 0;
            try
            {
                ulong memTotalKb = 0;
                ulong memAvailableKb = 0;
                var hasTotal = false;
                var hasAvailable = false;

                foreach (var line in File.ReadLines("/proc/meminfo"))
                {
                    if (line.StartsWith("MemTotal:", StringComparison.Ordinal))
                        hasTotal = TryParseKbValue(line, out memTotalKb);
                    else if (line.StartsWith("MemAvailable:", StringComparison.Ordinal))
                        hasAvailable = TryParseKbValue(line, out memAvailableKb);

                    if (hasTotal && hasAvailable)
                        break;
                }

                if (!hasTotal || !hasAvailable || memTotalKb == 0)
                    return false;

                totalBytes = memTotalKb * 1024.0;
                usedBytes = memTotalKb >= memAvailableKb ? (memTotalKb - memAvailableKb) * 1024.0 : 0.0;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryParseKbValue(string line, out ulong kb)
        {
            kb = 0;
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 2 && ulong.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out kb);
        }

        private (double UsedRatio, double FreeBytes) SampleDisk()
        {
            try
            {
                var drive = new DriveInfo(_diskPath);
                if (drive.TotalSize <= 0)
                    return (0.0, 0.0);
                var free = drive.AvailableFreeSpace;
                var used = drive.TotalSize - free;
                return (Math.Clamp((double)used / drive.TotalSize, 0.0, 1.0), free);
            }
            catch
            {
                return (0.0, 0.0);
            }
        }

        private static string ResolveDiskPath(string configured)
        {
            var target = Path.GetFullPath(string.IsNullOrWhiteSpace(configured) ? "." : configured);
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                var root = Path.GetPathRoot(target);
                return string.IsNullOrEmpty(root) ? target : root;
            }

            // Preserve mounted filesystem path on Linux/macOS instead of collapsing to "/".
            var current = target;
            while (!Directory.Exists(current))
            {
                var parent = Path.GetDirectoryName(current);
                if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.Ordinal))
                    break;
                current = parent;
            }
            return Directory.Exists(current) ? current : (Path.GetPathRoot(target) ?? "/");
        }
    }
}
