// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder
// Purpose: Cross-platform host metrics input (Linux /proc, Windows kernel32, explicit process fallback on other OSes).

using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Terun.Recorder
{
    /// <summary>Periodically samples host CPU, physical memory, and disk metrics once per tick with one shared timestamp.</summary>
    public sealed class HostMetricsInput : IRecorderInput
    {
        private readonly TimeSpan _interval;
        private readonly Func<long> _clockNs;
        private readonly string _diskPath;
        private readonly bool _forceProcessFallback;
        private readonly object _gate = new object();
        private readonly object _sampleLock = new object();

        private Timer _timer;
        private Action<RecorderSample> _emit;
        private volatile bool _stopped;
        private bool _hasPrevHostCpu;
        private ulong _prevTotalCpu;
        private ulong _prevIdleCpu;
        private DateTime _prevWallUtc;
        private TimeSpan _prevProcTime;

        public HostMetricsInput(
            TimeSpan interval,
            Func<long> clockNs = null,
            string diskPath = null)
            : this(interval, clockNs, diskPath, forceProcessFallback: false)
        {
        }

        internal HostMetricsInput(
            TimeSpan interval,
            Func<long> clockNs,
            string diskPath,
            bool forceProcessFallback)
        {
            if (interval <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(interval));
            _interval = interval;
            _clockNs = clockNs ?? DefaultUnixTimestampNs;
            _diskPath = ResolveDiskPath(diskPath);
            _forceProcessFallback = forceProcessFallback;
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
            var (cpuPercent, isHostCpu) = SampleCpuPercent();
            var (memUsedBytes, memTotalBytes, isHostMemory) = SampleMemoryBytes();
            var (diskUsedRatio, diskFreeBytes) = SampleDisk();

            if (isHostCpu)
                emit(RecorderSample.CreateScalar("/host/cpu_percent", cpuPercent, timestampNs));
            else
                emit(RecorderSample.CreateScalar("/process/cpu_percent", cpuPercent, timestampNs));

            if (isHostMemory)
            {
                emit(RecorderSample.CreateScalar("/host/memory_used_bytes", memUsedBytes, timestampNs));
                emit(RecorderSample.CreateScalar("/host/memory_total_bytes", memTotalBytes, timestampNs));
            }
            else
            {
                emit(RecorderSample.CreateScalar("/process/memory_working_set_bytes", memUsedBytes, timestampNs));
                emit(RecorderSample.CreateScalar("/process/memory_available_bytes", memTotalBytes, timestampNs));
            }

            emit(RecorderSample.CreateScalar("/host/disk_used_ratio", diskUsedRatio, timestampNs));
            emit(RecorderSample.CreateScalar("/host/disk_free_bytes", diskFreeBytes, timestampNs));

            var scope = (isHostCpu && isHostMemory) ? "host" : (isHostCpu || isHostMemory) ? "mixed" : "process-fallback";
            var memMiB = memUsedBytes / (1024.0 * 1024.0);
            emit(RecorderSample.CreateText(
                "/host/heartbeat",
                $"host={Environment.MachineName} scope={scope} cpu={cpuPercent.ToString("F1", CultureInfo.InvariantCulture)}% mem={memMiB.ToString("F1", CultureInfo.InvariantCulture)}MiB disk={diskUsedRatio.ToString("P1", CultureInfo.InvariantCulture)}",
                "INFO",
                timestampNs));
        }

        internal static long DefaultUnixTimestampNs()
        {
            var now = DateTimeOffset.UtcNow;
            return now.ToUnixTimeMilliseconds() * 1_000_000L
                   + (now.Ticks % TimeSpan.TicksPerMillisecond) * 100L;
        }

        private (double Percent, bool IsHostScope) SampleCpuPercent()
        {
            if (!_forceProcessFallback && TryReadHostCpuCounters(out var total, out var idle))
            {
                if (_hasPrevHostCpu && total > _prevTotalCpu)
                {
                    var percent = ComputeCpuPercent(_prevTotalCpu, _prevIdleCpu, total, idle);
                    _prevTotalCpu = total;
                    _prevIdleCpu = idle;
                    return (percent, true);
                }

                _prevTotalCpu = total;
                _prevIdleCpu = idle;
                _hasPrevHostCpu = true;
                return (0.0, true);
            }

            // Explicit process-scope fallback for platforms without host CPU counters.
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
                return (Math.Clamp(100.0 * cpuMs / (elapsedMs * Math.Max(1, Environment.ProcessorCount)), 0.0, 100.0), false);
            }

            _prevWallUtc = now;
            _prevProcTime = procTime;
            return (0.0, false);
        }

        private static bool TryReadHostCpuCounters(out ulong total, out ulong idle)
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                return TryReadLinuxProcStat(out total, out idle);
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                return TryReadWindowsSystemTimes(out total, out idle);
            total = 0;
            idle = 0;
            return false;
        }

        private static bool TryReadWindowsSystemTimes(out ulong total, out ulong idle)
        {
            total = 0;
            idle = 0;
            try
            {
                if (!GetSystemTimes(out var idleTime, out var kernelTime, out var userTime))
                    return false;
                return TryComputeWindowsCpuCounters(idleTime, kernelTime, userTime, out total, out idle);
            }
            catch
            {
                return false;
            }
        }

        internal static bool TryComputeWindowsCpuCounters(
            ulong idleTime,
            ulong kernelTime,
            ulong userTime,
            out ulong total,
            out ulong idle)
        {
            // Win32 GetSystemTimes includes idleTime inside kernelTime.
            if (kernelTime < idleTime)
            {
                total = 0;
                idle = 0;
                return false;
            }

            total = unchecked(kernelTime + userTime);
            idle = idleTime;
            return total > 0;
        }

        internal static double ComputeCpuPercent(ulong prevTotal, ulong prevIdle, ulong total, ulong idle)
        {
            if (total <= prevTotal)
                return 0.0;
            var dTotal = total - prevTotal;
            var dIdle = idle >= prevIdle ? idle - prevIdle : 0UL;
            var busy = dTotal >= dIdle ? dTotal - dIdle : 0UL;
            return Math.Clamp(100.0 * busy / dTotal, 0.0, 100.0);
        }

        internal static double ComputeMemoryUsedBytes(ulong totalBytes, ulong availBytes)
            => totalBytes >= availBytes ? (double)(totalBytes - availBytes) : 0.0;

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

        private (double UsedBytes, double TotalBytes, bool IsHostScope) SampleMemoryBytes()
        {
            if (!_forceProcessFallback)
            {
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux) && TryReadLinuxMemInfo(out var linuxUsed, out var linuxTotal))
                    return (linuxUsed, linuxTotal, true);
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && TryReadWindowsMemoryStatus(out var winUsed, out var winTotal))
                    return (winUsed, winTotal, true);
            }

            var gcInfo = GC.GetGCMemoryInfo();
            var fallbackAvail = gcInfo.TotalAvailableMemoryBytes > 0 ? (double)gcInfo.TotalAvailableMemoryBytes : 0.0;
            var fallbackUsed = (double)Environment.WorkingSet;
            return (fallbackUsed, fallbackAvail, false);
        }

        private static bool TryReadWindowsMemoryStatus(out double usedBytes, out double totalBytes)
        {
            usedBytes = 0;
            totalBytes = 0;
            try
            {
                var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
                if (!GlobalMemoryStatusEx(ref status) || status.ullTotalPhys == 0)
                    return false;
                totalBytes = (double)status.ullTotalPhys;
                usedBytes = ComputeMemoryUsedBytes(status.ullTotalPhys, status.ullAvailPhys);
                return true;
            }
            catch
            {
                return false;
            }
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
                usedBytes = ComputeMemoryUsedBytes(memTotalKb, memAvailableKb) * 1024.0;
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

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern bool GetSystemTimes(out ulong idleTime, out ulong kernelTime, out ulong userTime);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
    }
}
