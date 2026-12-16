// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using Unity.FoxgloveSDK.Components;
using UnityEngine;

namespace Unity.FoxgloveSDK.Rerun.Samples
{
    public sealed partial class MultiEndpointTelemetry : MonoBehaviour
    {
        public enum Routes { Dual, Rerun, Native }

        [SerializeField] private FoxgloveManager _manager;
        [SerializeField] private Rigidbody _rig;
        [SerializeField] private Routes _initialRoutes;
        [SerializeField] private GameObject _raw;
        [SerializeField] private GameObject _packed;

        private static readonly Type NativeProvider = Type.GetType(
            "Unity2Foxglove.Ros2ForUnity.Native.FoxRunRos2TransportProvider, Unity2Foxglove.Ros2ForUnity.Native");
        private Behaviour _native;
        private Routes _routes;
        private GUIStyle _title;
        private GUIStyle _caption;
        private GUIStyle _button;
        private float _angle;
        private Material _paint;
        private Material _slate;
        private Material _white;

        [FoxRun("/sample/yaw", Hz = 10f)]
        private float Yaw => _angle;

        private void Start()
        {
            BuildRange();
            SelectRoutes(_initialRoutes == Routes.Native && NativeProvider == null ? Routes.Rerun : _initialRoutes);
        }

        public void SelectRoutes(Routes routes)
        {
            if (routes == Routes.Native && NativeProvider == null)
                throw new InvalidOperationException("Install and enable the ROS2 For Unity Native adapter first.");

            var host = _manager.gameObject;
            _rig.gameObject.SetActive(false);
            _raw.SetActive(routes != Routes.Native);
            _packed.SetActive(routes == Routes.Native);
            host.SetActive(false);
            var providers = new List<string> { RerunTransportProvider.ProviderId };
            if (routes == Routes.Dual)
                providers.Add(FoxgloveWebSocketTransport.Id);
            if (routes == Routes.Native)
            {
                if (_native == null)
                    _native = (Behaviour)host.AddComponent(NativeProvider);
                providers.Add(((IFoxRunTransportProvider)_native).Id.Value);
            }
            if (_native != null)
                _native.enabled = routes == Routes.Native;
            _manager.ConfigureFoxRunTransports(providers, false, null);
            _routes = routes;
            host.SetActive(true);
            if (routes == Routes.Dual)
                _manager.StartServer();
            _rig.gameObject.SetActive(true);
        }

        private void FixedUpdate()
        {
            _angle = 26f * Mathf.Sin(Time.fixedTime * 0.55f);
            _rig.MoveRotation(Quaternion.Euler(0, _angle, 0));
        }

        private void BuildRange()
        {
            var lightObject = new GameObject("Range lighting");
            lightObject.transform.SetParent(transform);
            lightObject.transform.rotation = Quaternion.Euler(46, -28, 0);
            var sun = lightObject.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.35f;
            sun.shadows = LightShadows.Soft;
            var shader = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline == null
                ? Shader.Find("Standard") : Shader.Find("Universal Render Pipeline/Lit");
            _paint = new Material(shader) { color = new Color(1f, .35f, .08f) };
            _slate = new Material(shader) { color = new Color(.18f, .27f, .34f) };
            _white = new Material(shader) { color = new Color(.84f, .89f, .9f) };
            PlaceTarget("Floor", new Vector3(0, -.15f, 0), new Vector3(26, .3f, 26), _slate);
            for (int i = 0; i < 16; i++)
            {
                float heading = i * 22.5f;
                var radial = Quaternion.Euler(0, heading, 0) * Vector3.forward;
                float distance = 6f + 1.5f * (i % 3);
                float height = 3f + i % 4;
                PlaceTarget("Reflector", radial * distance + Vector3.up * (height / 2),
                    new Vector3(1.4f, height, 1.4f), i % 2 == 0 ? _paint : _white);
                PlaceTarget("Stripe", radial * distance + Vector3.up * 1.4f,
                    new Vector3(1.43f, .28f, 1.43f), _slate);
                PlaceTarget("Guide", radial * (distance / 2) + Vector3.up * .01f,
                    new Vector3(.06f, .02f, distance), _white).rotation = Quaternion.Euler(0, heading, 0);
            }
            Physics.SyncTransforms();
        }

        private Transform PlaceTarget(string label, Vector3 position, Vector3 size, Material material)
        {
            var block = GameObject.CreatePrimitive(PrimitiveType.Cube);
            block.name = label;
            block.layer = 8;
            block.transform.SetParent(transform);
            block.transform.position = position;
            block.transform.localScale = size;
            block.GetComponent<MeshRenderer>().sharedMaterial = material;
            return block.transform;
        }

        private void OnDestroy()
        {
            Destroy(_paint);
            Destroy(_slate);
            Destroy(_white);
        }

        private void OnGUI()
        {
            _title ??= new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold };
            _caption ??= new GUIStyle(GUI.skin.label) { fontSize = 13, wordWrap = true };
            _button ??= new GUIStyle(GUI.skin.button) { fontSize = 13, fixedHeight = 34 };
            GUILayout.BeginArea(new Rect(16, 16, Mathf.Min(400, Screen.width - 32), 245), GUI.skin.box);
            GUILayout.Label("Sensor range", _title);
            GUILayout.Label($"Yaw  {_angle,6:F1}°     •     JPEG     IMU     LiDAR", _caption);
            GUILayout.BeginHorizontal();
            RouteButton(Routes.Dual, "Foxglove + Rerun");
            RouteButton(Routes.Rerun, "Rerun");
            RouteButton(Routes.Native, "ROS2 + Rerun");
            GUILayout.EndHorizontal();
            var session = _manager.ActiveFoxRunTransportSession;
            if (session != null && session.TryGetPublishTransport(new FoxRunTransportId(RerunTransportProvider.ProviderId),
                    out var output) && output is IRerunProviderDiagnosticsSource diagnostics)
            {
                var state = diagnostics.OutputDiagnostics;
                GUILayout.Label($"Session {state.SessionGeneration}     WebSocket {(_manager.IsRunning ? "on" : "off")}", _caption);
                GUILayout.Label($"RRD   {state.File.Written} written    {state.File.Dropped} dropped", _caption);
                GUILayout.Label($"Live   {state.Live.LiveState}    {state.Live.SentDataCount} sent", _caption);
                if (state.File.IsFaulted)
                    GUILayout.Label(state.File.LastError, _caption);
            }
            else
                GUILayout.Label(_manager.LastFoxRunTransportSessionCaptureError?.Reason ?? "Starting…", _caption);
            if (NativeProvider == null)
                GUILayout.Label("Install ROS2 For Unity Native to enable DDS.", _caption);
            GUILayout.EndArea();
        }

        private void RouteButton(Routes routes, string label)
        {
            GUI.enabled = routes != _routes && (routes != Routes.Native || NativeProvider != null);
            if (GUILayout.Button(label, _button))
                SelectRoutes(routes);
            GUI.enabled = true;
        }
    }
}
