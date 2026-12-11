// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core/Recording
// Purpose: Manages MCAP recording lifecycle — creates the McapRecorder,
// attaches it to a session via dual-write hooks, captures parameter
// snapshots, and tracks parameter changes for metadata.

using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;

namespace Unity.FoxgloveSDK.Core
{
    /// <summary>
    /// Manages the MCAP recording lifecycle. Created by FoxgloveRuntime
    /// and attached to a FoxgloveSession on Start. Captures parameter
    /// snapshots and change events as MCAP metadata.
    /// </summary>
    public class RecordingController : IDisposable, IRecordingStateReader
    {
        /// <summary>Active MCAP recorder, or null when not recording.</summary>
        private McapRecorder _recorder;
        /// <summary>Atomic configuration snapshot for the next recorder.</summary>
        private RecordingConfiguration _recordingConfiguration;
        private readonly IFoxgloveLogger _logger;
        private readonly IFoxgloveClock _clock;
        private readonly ISchemaRegistry _schemaRegistry;
        private readonly Func<string, Stream> _openRecordingStream;
        private readonly object _lifecycleGate = new object();
        private FoxgloveParameterStore _parameters;
        private FoxgloveSession _session;

        /// <summary>
        /// Indicates whether recording is configured or active. Concurrent enable/disable
        /// calls can observe a transitional snapshot and must re-check before acting.
        /// </summary>
        public bool IsEnabled => Volatile.Read(ref _recordingConfiguration) != null || Volatile.Read(ref _recorder) != null;
        /// <inheritdoc cref="IRecordingStateReader.CoordinateMode"/>
        public string CoordinateMode => OutputCoordinateMode;

        /// <summary>External coordinate convention recorded on output channels.</summary>
        public string OutputCoordinateMode =>
            Volatile.Read(ref _recordingConfiguration)?.OutputCoordinateMode ?? "";

        /// <summary>External coordinate convention recorded on input channels.</summary>
        public string InputCoordinateMode =>
            Volatile.Read(ref _recordingConfiguration)?.InputCoordinateMode ?? "";

        /// <summary>
        /// Creates a recording controller with the provided logger.
        /// Uses a default <see cref="Transport.SystemClock"/> for timestamp generation.
        /// </summary>
        public RecordingController(IFoxgloveLogger logger) : this(logger, new Transport.SystemClock(), null) { }

        /// <summary>
        /// Creates a recording controller with the provided logger and clock.
        /// </summary>
        public RecordingController(IFoxgloveLogger logger, IFoxgloveClock clock)
            : this(logger, clock, null) { }

        /// <summary>
        /// Creates a recording controller with the provided logger and clock.
        /// </summary>
        public RecordingController(
            IFoxgloveLogger logger,
            IFoxgloveClock clock,
            ISchemaRegistry schemaRegistry = null)
            : this(logger, clock, schemaRegistry, static path => new FileStream(path, FileMode.Create, FileAccess.Write))
        {
        }

        internal RecordingController(
            IFoxgloveLogger logger,
            IFoxgloveClock clock,
            ISchemaRegistry schemaRegistry,
            Func<string, Stream> openRecordingStream)
        {
            _logger = logger;
            _clock = clock;
            _schemaRegistry = schemaRegistry;
            _openRecordingStream = openRecordingStream;
        }

        /// <summary>
        /// Enable recording for the next session start.
        /// <para>Pass <c>chunkSizeBytes</c>, <c>compression</c> (e.g. "zstd"), and
        /// <c>coordinateMode</c> to configure the MCAP file.</para>
        /// </summary>
        public void Enable(string filePath, int chunkSizeBytes = McapRecorder.DefaultChunkSizeBytes, string compression = "", string coordinateMode = "")
            => Enable(
                filePath,
                new McapWriterOptions { ChunkSizeBytes = chunkSizeBytes, Compression = compression },
                coordinateMode,
                coordinateMode);

        /// <summary>Enable recording with separate external output and input coordinate conventions.</summary>
        public void Enable(
            string filePath,
            int chunkSizeBytes,
            string compression,
            string outputCoordinateMode,
            string inputCoordinateMode)
            => Enable(
                filePath,
                new McapWriterOptions { ChunkSizeBytes = chunkSizeBytes, Compression = compression },
                outputCoordinateMode,
                inputCoordinateMode);

        /// <summary>
        /// Enable recording with advanced MCAP writer options for the next session start.
        /// </summary>
        public void Enable(string filePath, McapWriterOptions options, string coordinateMode = "")
            => Enable(filePath, options, coordinateMode, coordinateMode);

        /// <summary>Enable recording with paired coordinate conventions for newly created MCAP channels.</summary>
        public void Enable(
            string filePath,
            McapWriterOptions options,
            string outputCoordinateMode,
            string inputCoordinateMode)
        {
            var normalized = McapWriterOptions.Normalize(options);
            lock (_lifecycleGate)
            {
                Volatile.Write(
                    ref _recordingConfiguration,
                    new RecordingConfiguration(
                        filePath,
                        normalized,
                        outputCoordinateMode ?? "",
                        inputCoordinateMode ?? ""));
            }
        }

        /// <summary>Set the coordinate mode after recording was enabled.</summary>
        public void SetCoordinateMode(string mode)
            => SetCoordinateModes(mode, mode);

        /// <summary>Set the paired coordinate conventions after recording was enabled.</summary>
        public void SetCoordinateModes(string outputMode, string inputMode)
        {
            lock (_lifecycleGate)
            {
                var current = Volatile.Read(ref _recordingConfiguration);
                if (current == null)
                    return;

                var normalizedOutputMode = outputMode ?? "";
                var normalizedInputMode = inputMode ?? "";

                Volatile.Write(
                    ref _recordingConfiguration,
                    new RecordingConfiguration(
                        current.FilePath,
                        current.WriterOptions,
                        normalizedOutputMode,
                        normalizedInputMode));

                var recorder = Volatile.Read(ref _recorder);
                if (recorder != null)
                {
                    recorder.OutputCoordinateMode = normalizedOutputMode;
                    recorder.InputCoordinateMode = normalizedInputMode;
                }
            }
        }

        /// <summary>Disable recording without destroying any in-flight state.</summary>
        public void Disable()
        {
            lock (_lifecycleGate)
            {
                Volatile.Write(ref _recordingConfiguration, null);
                DetachFromSessionLocked();
            }
        }

        /// <summary>
        /// Attach the recorder to a session on start.
        /// Uses the clock supplied at construction time.
        /// </summary>
        public void AttachToSession(FoxgloveParameterStore parameters, FoxgloveSession session)
        {
            AttachToSessionCore(parameters, session);
        }

        /// <summary>
        /// Attach the recorder to a session on start with an externally provided clock.
        /// </summary>
        [Obsolete("Use AttachToSession(FoxgloveParameterStore, FoxgloveSession) — the clock is now supplied through the constructor.")]
        public void AttachToSession(PlaybackClock clock, FoxgloveParameterStore parameters, FoxgloveSession session)
        {
            AttachToSessionCore(parameters, session);
        }

        private void AttachToSessionCore(FoxgloveParameterStore parameters, FoxgloveSession session)
        {
            lock (_lifecycleGate)
                AttachToSessionLocked(parameters, session);
        }

        private void AttachToSessionLocked(FoxgloveParameterStore parameters, FoxgloveSession session)
        {
            if (Volatile.Read(ref _recorder) != null)
                DetachFromSessionLocked();

            var configuration = Volatile.Read(ref _recordingConfiguration);
            if (configuration == null || configuration.FilePath == null) return;
            Volatile.Write(ref _parameters, parameters);

            Stream fileStream = null;
            McapRecorder recorder = null;
            try
            {
                fileStream = _openRecordingStream(configuration.FilePath);
                recorder = new McapRecorder(fileStream, _logger, configuration.WriterOptions, leaveOpen: false);
                recorder.OutputCoordinateMode = configuration.OutputCoordinateMode;
                recorder.InputCoordinateMode = configuration.InputCoordinateMode;

                // Defer session attachment until snapshot and event wiring succeed.
                // If the snapshot or event subscription throws, the recorder and
                // stream remain owned locally and are cleaned up in catch.
                var allParams = parameters.GetAllWireParameters();
                var snapshotTime = _clock.NowNs;
                var snapshot = new List<object>();
                foreach (var p in allParams)
                    snapshot.Add(new { name = p.Name, type = p.Type, value = p.Value, timestamp = snapshotTime });
                recorder.WriteMetadata("foxglove.parameters.snapshot",
                    JsonConvert.SerializeObject(snapshot));
                TryWriteFoxRunSchemaMetadata(recorder);
                parameters.OnParameterChanged -= OnParameterChanged;
                parameters.OnParameterChanged += OnParameterChanged;

                // All setup succeeded — transfer ownership to session
                session.SetRecorder(recorder);
                fileStream = null;
                Volatile.Write(ref _session, session);
                Volatile.Write(ref _recorder, recorder);
                recorder = null;
            }
            catch (Exception ex)
            {
                parameters.OnParameterChanged -= OnParameterChanged;
                session.SetRecorder(null);
                recorder?.Dispose();
                fileStream?.Dispose();
                Volatile.Write(ref _recorder, null);
                Volatile.Write(ref _session, null);
                Volatile.Write(ref _parameters, null);
                _logger.LogError($"Failed to start MCAP recording: {ex.Message}");
            }
        }

        private void TryWriteFoxRunSchemaMetadata(McapRecorder recorder)
        {
            if (recorder == null || !FoxRunSchemaInfoRegistry.HasGeneratedSchemaInfo)
                return;

            if (FoxRunSchemaInfoRegistry.HasConflict)
            {
                _logger.LogWarning(
                    "Skipping FoxRun schema metadata for MCAP recording because generated schema authority is conflicted.");
                return;
            }

            try
            {
                var sdkHash = SdkWireSchemaIdentity.TryCompute(_schemaRegistry, out var computedHash)
                    ? computedHash
                    : string.Empty;
                if (FoxRunSchemaMcapMetadata.TryCreateJson(
                    FoxRunSchemaInfoRegistry.Current,
                    sdkHash,
                    out var json))
                    recorder.WriteMetadata(FoxRunSchemaMcapMetadata.MetadataName, json);
            }
            catch (Exception ex)
            {
                _logger.LogWarning($"Skipping FoxRun schema metadata for MCAP recording: {ex.Message}");
            }
        }

        private void TryWriteSdkWireSchemaMetadata(McapRecorder recorder)
        {
            var schemas = recorder?.GetRecordedSchemaSnapshot();
            var components = recorder?.GetRecordedComponentContractSnapshot();
            if (schemas == null
                || components == null
                || !SdkWireSchemaIdentity.TryCompute(schemas, components, out var hash)
                || !SdkWireSchemaMcapMetadata.TryCreateJson(hash, components, out var json))
                return;

            try
            {
                recorder.WriteMetadata(SdkWireSchemaMcapMetadata.MetadataName, json);
            }
            catch (Exception ex)
            {
                _logger.LogWarning($"Skipping SDK wire-schema metadata for MCAP recording: {ex.Message}");
            }
        }

        /// <summary>
        /// Detach the recorder from the session.
        /// <para>Unsubscribes parameter change events, closes and disposes the recorder.</para>
        /// </summary>
        public void DetachFromSession()
        {
            lock (_lifecycleGate)
                DetachFromSessionLocked();
        }

        private void DetachFromSessionLocked()
        {
            var session = Interlocked.Exchange(ref _session, null);
            session?.SetRecorder(null);

            var recorder = Interlocked.Exchange(ref _recorder, null);

            var parameters = Interlocked.Exchange(ref _parameters, null);
            if (parameters != null) parameters.OnParameterChanged -= OnParameterChanged;

            if (recorder != null)
            {
                TryWriteSdkWireSchemaMetadata(recorder);
                DisposeRecorderBestEffort(recorder);
            }
        }

        private void DisposeRecorderBestEffort(McapRecorder recorder)
        {
            try
            {
                recorder.Dispose();
            }
            catch (Exception ex)
            {
                _logger?.LogWarning($"MCAP recorder dispose failed during shutdown; continuing: {ex.Message}");
            }
        }

        /// <summary>Callback invoked when a registered parameter changes; writes a metadata entry.</summary>
        private void OnParameterChanged(string name, JToken value, string type)
        {
            var recorder = Volatile.Read(ref _recorder);
            if (recorder == null)
                return;

            try
            {
                var timestamp = _clock.NowNs;
                var entry = JsonConvert.SerializeObject(new ParameterMetadataEntry
                {
                    Name = name,
                    Type = type,
                    Value = value,
                    Timestamp = timestamp
                });
                recorder.WriteMetadata("foxglove.parameters", entry);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning($"MCAP parameter metadata write failed; continuing: {ex.Message}");
            }
        }

        /// <summary>Detach and dispose all resources.</summary>
        public void Dispose() => DetachFromSession();

        private sealed class RecordingConfiguration
        {
            public RecordingConfiguration(
                string filePath,
                McapWriterOptions writerOptions,
                string outputCoordinateMode,
                string inputCoordinateMode)
            {
                FilePath = filePath;
                WriterOptions = writerOptions;
                OutputCoordinateMode = outputCoordinateMode ?? "";
                InputCoordinateMode = inputCoordinateMode ?? "";
            }

            public string FilePath { get; }
            public McapWriterOptions WriterOptions { get; }
            public string OutputCoordinateMode { get; }
            public string InputCoordinateMode { get; }
        }

        private sealed class ParameterMetadataEntry
        {
            [JsonProperty("name")]
            public string Name { get; set; }

            [JsonProperty("type")]
            public string Type { get; set; }

            [JsonProperty("value")]
            public JToken Value { get; set; }

            [JsonProperty("timestamp")]
            public ulong Timestamp { get; set; }
        }
    }
}
