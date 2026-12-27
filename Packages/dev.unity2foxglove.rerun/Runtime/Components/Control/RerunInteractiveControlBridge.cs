// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Control
// Purpose: Implements local loopback sidecar control for interactive Unity samples.

using System.Collections.Generic;
using Unity.RerunSDK.Unity.Control;
using UnityEngine;

namespace Unity.RerunSDK.Unity
{
    /// <summary>
    /// Provides Rerun Interactive Control Bridge support for Unity2Rerun.
    /// </summary>
    [AddComponentMenu("Rerun/Control/Rerun Interactive Control Bridge")]
    public class RerunInteractiveControlBridge : MonoBehaviour
    {
        /// <summary>Maximum number of warning messages forwarded to Rerun per frame.</summary>
        private const int MaxWarningsPerFrame = 10;
        /// <summary>Maximum number of queued warning messages buffered between frames.</summary>
        private const int MaxPendingWarnings = 128;
        /// <summary>Maximum number of queued control commands awaiting main-thread application.</summary>
        private const int MaxPendingCommands = 64;

        [SerializeField, Tooltip("Target RerunManager for command logs and metrics.")]
        private RerunManager _manager;

        [SerializeField, Tooltip("Transform controlled by the sidecar panel.")]
        private Transform _target;

        [SerializeField, Tooltip("Preferred loopback port. Use 0 for an ephemeral port; falls back to free port if unavailable.")]
        private int _preferredPort = 18765;

        [SerializeField, Tooltip("Start the sidecar control server when this component is enabled. Disabled by default for security.")]
        private bool _startOnEnable = false;

        [SerializeField, Tooltip("Allow starting the sidecar control server in standalone Player builds (Editor-only by default).")]
        private bool _allowInStandalonePlayer = false;

        [SerializeField, Tooltip("Current control URL. Read-only at runtime.")]
        private string _controlUrl = "";

        private readonly Queue<RerunControlCommand> _pendingCommands = new();
        private readonly Queue<string> _pendingWarnings = new();
        private readonly object _gate = new();
        private RerunControlServer _server;
        private RerunControlState _state;
        private Vector3 _initialPosition;
        private Quaternion _initialRotation;
        private Vector3 _initialScale;
        private int _commandCount;
        private string _lastCommand = "";

        public string ControlUrl => _controlUrl;
        public string AuthorizedControlUrl => _server != null ? _server.AuthorizedControlUrl : "";
        public int CommandCount => _commandCount;
        internal RerunManager AssignedManager => _manager;

        private void Awake()
        {
            if (_target == null)
                _target = transform;

            _initialPosition = _target.position;
            _initialRotation = _target.rotation;
            _initialScale = _target.localScale;
            RefreshState();
        }

        private void OnEnable()
        {
            if (_startOnEnable)
                StartServer();
        }

        private void OnDisable()
        {
            StopServer();
        }

        private void Update()
        {
            DrainWarnings();
            DrainCommands();
            RefreshState();
        }
        /// <summary>
        /// Handles the StartServer workflow for this component.
        /// </summary>
        [ContextMenu("Start Control Server")]
        public void StartServer()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("[RerunControl] Sidecar control server can only be started in Play Mode.");
                return;
            }

            if (_server != null && _server.IsRunning)
                return;

#if !UNITY_EDITOR
            if (!_allowInStandalonePlayer)
            {
                Debug.LogWarning("[RerunControl] Sidecar control server is disabled in standalone builds unless _allowInStandalonePlayer is enabled.");
                return;
            }
#endif

            _server = new RerunControlServer(GetStateSnapshot, EnqueueCommand);
            _server.Warning += EnqueueWarning;
            _server.Start(Mathf.Max(0, _preferredPort));
            _controlUrl = _server.ControlUrl;
            RefreshState();
            LogText($"Authenticated control server started at {_controlUrl}", "INFO");
        }
        /// <summary>
        /// Handles the StopServer workflow for this component.
        /// </summary>
        [ContextMenu("Stop Control Server")]
        public void StopServer()
        {
            if (_server == null)
                return;

            LogText("Control server stopped", "INFO");
            _server.Warning -= EnqueueWarning;
            _server.Dispose();
            _server = null;
            _controlUrl = "";
            RefreshState();
        }

        /// <summary>
        /// Opens the authenticated loopback control page in the local browser without writing the session token to logs or RRD output.
        /// </summary>
        [ContextMenu("Open Authorized Control Panel")]
        public void OpenAuthorizedControlPanel()
        {
            if (!Application.isPlaying)
            {
                Debug.LogWarning("[RerunControl] Sidecar control panel is only available in Play Mode.");
                return;
            }

            if (string.IsNullOrEmpty(AuthorizedControlUrl))
            {
                Debug.LogWarning("[RerunControl] Start the control server before opening the authorized control panel.");
                return;
            }

            Application.OpenURL(AuthorizedControlUrl);
        }

        internal RerunControlCommandResult EnqueueCommand(RerunControlCommand command)
        {
            if (RerunManager.IsSceneReplayed)
                return RerunControlCommandResult.Failure("A recording is being replayed. Stop the replay to control the object.");
            lock (_gate)
            {
                if (_pendingCommands.Count >= MaxPendingCommands)
                    return RerunControlCommandResult.Failure("Control command queue is full.");
                _pendingCommands.Enqueue(command);
            }
            return RerunControlCommandResult.Success();
        }

        private void EnqueueWarning(string message)
        {
            lock (_gate)
            {
                if (_pendingWarnings.Count < MaxPendingWarnings)
                    _pendingWarnings.Enqueue(message);
            }
        }

        private RerunControlState GetStateSnapshot()
        {
            lock (_gate)
            {
                return _state;
            }
        }

        private void DrainWarnings()
        {
            var logged = 0;
            var suppressed = 0;

            while (true)
            {
                string warning;
                lock (_gate)
                {
                    if (_pendingWarnings.Count == 0)
                        break;
                    warning = _pendingWarnings.Dequeue();
                }

                if (logged < MaxWarningsPerFrame)
                {
                    Debug.LogWarning($"[RerunControl] {warning}");
                    LogText(warning, "WARN");
                    logged++;
                }
                else
                {
                    suppressed++;
                }
            }

            if (suppressed > 0)
            {
                var message = $"{suppressed} sidecar warnings suppressed this frame.";
                Debug.LogWarning($"[RerunControl] {message}");
                LogText(message, "WARN");
            }
        }

        private void DrainCommands()
        {
            while (true)
            {
                RerunControlCommand command;
                lock (_gate)
                {
                    if (_pendingCommands.Count == 0)
                        return;
                    command = _pendingCommands.Dequeue();
                }

                if (!RerunManager.IsSceneReplayed)
                    ApplyCommand(command);
            }
        }

        private void ApplyCommand(RerunControlCommand command)
        {
            if (_target == null)
                return;

            switch (command.Type)
            {
                case RerunControlCommandType.SetPose:
                    if (command.HasPosition)
                        _target.position = ToVector3(command.Position);
                    if (command.HasRotationEuler)
                        _target.rotation = Quaternion.Euler(ToVector3(command.RotationEuler));
                    break;
                case RerunControlCommandType.SetScale:
                    if (command.HasScale)
                        _target.localScale = Vector3.one * Mathf.Max(0.001f, command.Scale);
                    break;
                case RerunControlCommandType.SetColor:
                    if (command.HasColor)
                        ApplyColor(ToColor(command.Color));
                    break;
                case RerunControlCommandType.ResetPose:
                    _target.position = _initialPosition;
                    _target.rotation = _initialRotation;
                    _target.localScale = _initialScale;
                    break;
            }

            _commandCount++;
            _lastCommand = RerunControlCommandNames.ToWireName(command.Type);
            RefreshState();
            LogText($"Applied command {_lastCommand}", "INFO");
            LogCommandCount();
        }

        private void ApplyColor(Color color)
        {
            var renderer = _target.GetComponent<Renderer>();
            if (renderer != null)
                renderer.material.color = color;
        }

        private void RefreshState()
        {
            if (_target == null)
                return;

            var renderer = _target.GetComponent<Renderer>();
            var color = renderer != null ? renderer.material.color : Color.white;
            var state = new RerunControlState
            {
                Position = FromVector3(_target.position),
                RotationEuler = FromVector3(_target.rotation.eulerAngles),
                Scale = _target.localScale.x,
                Color = FromColor(color),
                CommandCount = _commandCount,
                LastCommand = _lastCommand,
                ControlUrl = _controlUrl
            };

            lock (_gate)
            {
                _state = state;
            }
        }

        private void LogText(string message, string level)
        {
            var manager = _manager != null ? _manager : FindManager();
            if (manager != null && manager.IsRecording)
                manager.LogText("logs/rerun/control", message, level);
        }

        private void LogCommandCount()
        {
            var manager = _manager != null ? _manager : FindManager();
            if (manager != null && manager.IsRecording)
                manager.LogScalar("metrics/interactive/command_count", _commandCount);
        }

        private static RerunManager FindManager()
        {
#if UNITY_2023_1_OR_NEWER
            return FindFirstObjectByType<RerunManager>();
#else
            return FindObjectOfType<RerunManager>();
#endif
        }

        private static Vector3 ToVector3(RerunControlVector3 value)
        {
            return new Vector3(value.X, value.Y, value.Z);
        }

        private static RerunControlVector3 FromVector3(Vector3 value)
        {
            return new RerunControlVector3(value.x, value.y, value.z);
        }

        private static Color ToColor(RerunControlColor value)
        {
            return new Color(value.R, value.G, value.B, value.A);
        }

        private static RerunControlColor FromColor(Color value)
        {
            return new RerunControlColor(value.r, value.g, value.b, value.a);
        }
    }
}
