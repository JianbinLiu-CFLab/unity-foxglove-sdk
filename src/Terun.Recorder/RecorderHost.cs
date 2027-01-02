// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder
// Purpose: Coordinates validation, inputs, independent output sinks, fan-out, and graceful shutdown.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Unity.RerunSDK.Core;

namespace Terun.Recorder
{
    /// <summary>Headless dual-backend recorder host fanning each sample once to every enabled output queue.</summary>
    public sealed class RecorderHost : IDisposable
    {
        private readonly RecorderOptions _options;
        private readonly ClientMessageTranslator _translator;
        private readonly HashSet<string> _allowedInboundTopics;
        private readonly List<IRecorderInput> _inputs = new List<IRecorderInput>();
        private readonly Dictionary<string, IRecorderOutputSink> _sinks =
            new Dictionary<string, IRecorderOutputSink>(StringComparer.OrdinalIgnoreCase);
        private readonly List<IRecorderOutputSink> _sinkOrder = new List<IRecorderOutputSink>();
        private readonly object _lifecycleGate = new object();
        private readonly object _stopGate = new object();
        private readonly object _faultGate = new object();
        private readonly Action<string> _logError;

        private readonly CancellationTokenSource _fatalCts = new CancellationTokenSource();
        private bool _started;
        private volatile bool _stopped;
        private int _disposeStarted;
        private bool _disposed;
        private string _fatalSinkName;
        private Exception _fatalException;

        public RecorderHost(
            RecorderOptions options,
            IEnumerable<IRecorderInput> extraInputs = null,
            Action<string> logWarning = null,
            Action<string> logError = null)
        {
            if (options == null)
                throw new ArgumentNullException(nameof(options));

            // Snapshot mutable caller options before validation to prevent post-validation TOCTOU bypass.
            _options = options.Clone();
            _options.Validate();

            _translator = new ClientMessageTranslator(logWarning);
            _logError = logError ?? (msg => Console.Error.WriteLine($"[Terun.Recorder][Error] {msg}"));
            _allowedInboundTopics = _options.InboundSubscriptions != null && _options.InboundSubscriptions.Count > 0
                ? new HashSet<string>(_options.InboundSubscriptions, StringComparer.Ordinal)
                : null;

            // Register outbound/recording sinks before Foxglove WS so they are ready before clients connect.
            if (_options.EnableMcap)
                RegisterSink(new McapOutputSink(_options, OnSinkFatalFault));
            if (_options.EnableRerunLive)
                RegisterSink(new RerunLiveOutputSink(_options, _translator, OnSinkFatalFault));
            if (_options.EnableRerunRrd)
                RegisterSink(new RerunRrdOutputSink(_options, _translator, OnSinkFatalFault));
            if (_options.EnableFoxgloveWs)
                RegisterSink(new FoxgloveWsOutputSink(_options, HandleClientInbound, OnSinkFatalFault));

            if (_options.EnableHostMetrics)
                _inputs.Add(new HostMetricsInput(_options.HostMetricsInterval, _options.ClockNs, _options.Rotation?.OutputDirectory));

            if (extraInputs != null)
            {
                foreach (var input in extraInputs)
                {
                    if (input != null)
                        _inputs.Add(input);
                }
            }
        }

        public CancellationToken FatalFaultToken => _fatalCts.Token;

        public bool HasFatalFault
        {
            get
            {
                lock (_faultGate)
                    return _fatalException != null;
            }
        }

        public (string SinkName, Exception Exception) FatalFault
        {
            get
            {
                lock (_faultGate)
                    return (_fatalSinkName, _fatalException);
            }
        }

        public int? FoxgloveBoundPort => GetSink<FoxgloveWsOutputSink>(FoxgloveWsOutputSink.SinkName)?.BoundPort;

        public RerunLiveState? RerunLiveState => GetSink<RerunLiveOutputSink>(RerunLiveOutputSink.SinkName)?.LiveState;

        public IReadOnlyList<string> CompletedMcapFiles
        {
            get
            {
                var sink = GetSink<McapOutputSink>(McapOutputSink.SinkName);
                if (sink == null)
                    return Array.Empty<string>();
                lock (sink.CompletedFiles)
                    return sink.CompletedFiles.ToArray();
            }
        }

        public IReadOnlyList<string> CompletedRrdFiles
        {
            get
            {
                var sink = GetSink<RerunRrdOutputSink>(RerunRrdOutputSink.SinkName);
                if (sink == null)
                    return Array.Empty<string>();
                lock (sink.CompletedFiles)
                    return sink.CompletedFiles.ToArray();
            }
        }

        public void Start()
        {
            lock (_lifecycleGate)
            {
                if (_started || _stopped)
                    return;

                var startedSinks = new List<IRecorderOutputSink>();
                var startedInputs = new List<IRecorderInput>();
                try
                {
                    foreach (var sink in _sinkOrder)
                    {
                        sink.Start();
                        startedSinks.Add(sink);
                    }
                    foreach (var input in _inputs)
                    {
                        input.Start(Emit);
                        startedInputs.Add(input);
                    }
                    _started = true;
                }
                catch
                {
                    for (var i = startedInputs.Count - 1; i >= 0; i--)
                    {
                        try { startedInputs[i].Stop(); } catch { }
                    }
                    for (var i = startedSinks.Count - 1; i >= 0; i--)
                    {
                        try { startedSinks[i].Stop(_options.ShutdownTimeoutMilliseconds); } catch { }
                    }
                    throw;
                }
            }
        }

        /// <summary>Fans out one captured sample once to every enabled backend queue without blocking.</summary>
        public void Emit(RecorderSample sample)
        {
            if (sample == null || _stopped)
                return;

            foreach (var sink in _sinkOrder)
            {
                if (sample.FromClientInbound && string.Equals(sink.Name, FoxgloveWsOutputSink.SinkName, StringComparison.OrdinalIgnoreCase))
                    continue;
                sink.Enqueue(sample);
            }
        }

        /// <summary>Stops a single named output backend while keeping all other enabled backends running.</summary>
        public bool StopOutput(string sinkName)
        {
            if (string.IsNullOrWhiteSpace(sinkName) || !_sinks.TryGetValue(sinkName.Trim(), out var sink))
                return false;
            sink.Stop(_options.ShutdownTimeoutMilliseconds);
            return true;
        }

        public IReadOnlyList<RecorderBackendStats> GetStatsSnapshot()
        {
            var results = new List<RecorderBackendStats>(4);
            var names = new[]
            {
                FoxgloveWsOutputSink.SinkName,
                McapOutputSink.SinkName,
                RerunLiveOutputSink.SinkName,
                RerunRrdOutputSink.SinkName,
            };

            foreach (var name in names)
            {
                if (_sinks.TryGetValue(name, out var sink))
                    results.Add(sink.GetStatsSnapshot());
                else
                    results.Add(new RecorderBackendStats { Name = name, Enabled = false });
            }
            return results;
        }

        public void Stop()
        {
            // Serialize concurrent Stop()/Dispose() calls so callers never observe unfinalized outputs.
            lock (_stopGate)
            {
                lock (_lifecycleGate)
                    _stopped = true;

                foreach (var input in _inputs)
                {
                    try { input.Stop(); } catch { }
                }

                // Stop Foxglove WS first so trailing accepted inbound messages still drain into recording sinks.
                for (var i = _sinkOrder.Count - 1; i >= 0; i--)
                {
                    try { _sinkOrder[i].Stop(_options.ShutdownTimeoutMilliseconds); } catch { }
                }
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposeStarted, 1) != 0)
                return;

            Stop();
            foreach (var input in _inputs)
            {
                try { input.Dispose(); } catch { }
            }
            foreach (var sink in _sinkOrder)
            {
                try { sink.Dispose(); } catch { }
            }

            lock (_faultGate)
            {
                if (!_disposed)
                {
                    _disposed = true;
                    _fatalCts.Dispose();
                }
            }
        }

        private void RegisterSink(IRecorderOutputSink sink)
        {
            _sinks.Add(sink.Name, sink);
            _sinkOrder.Add(sink);
        }

        private T GetSink<T>(string name) where T : class, IRecorderOutputSink
            => _sinks.TryGetValue(name, out var sink) ? sink as T : null;

        private void HandleClientInbound(
            uint clientId,
            uint channelId,
            string topic,
            string encoding,
            string schemaName,
            string schemaEncoding,
            string schemaContent,
            byte[] payload,
            long timestampNs)
        {
            if (_stopped)
                return;

            var normalizedTopic = RecorderSample.NormalizeTopic(topic);
            if (_allowedInboundTopics != null && !_allowedInboundTopics.Contains(normalizedTopic))
                return;

            var sample = RecorderSample.CreateRaw(
                normalizedTopic,
                encoding,
                payload,
                timestampNs,
                schemaName: schemaName,
                schemaEncoding: schemaEncoding,
                schemaContent: schemaContent,
                fromClientInbound: true,
                sourceClientId: clientId,
                sourceChannelId: channelId);
            Emit(sample);
        }

        private void OnSinkFatalFault(string sinkName, Exception ex)
        {
            var firstFault = false;
            lock (_faultGate)
            {
                if (_fatalException == null)
                {
                    _fatalSinkName = sinkName;
                    _fatalException = ex;
                    firstFault = true;
                }

                if (firstFault && !_disposed)
                {
                    try { _fatalCts.Cancel(); } catch { }
                }
            }

            if (firstFault)
                _logError($"Fatal error in '{sinkName}': {ex?.Message}");
        }
    }
}
