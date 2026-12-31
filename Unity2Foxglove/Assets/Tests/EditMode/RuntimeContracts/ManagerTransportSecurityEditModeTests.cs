// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Assets/Tests/EditMode/RuntimeContracts
// Purpose: Unity EditMode behavioral contract tests for FoxgloveManager transport/security,
// Editor certificate tools, and non-throwing ordinary Provider publish boundaries.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Google.Protobuf.WellKnownTypes;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Unity2Foxglove.Ros2Bridge;
using Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Unity2Foxglove.Tests.EditMode.RuntimeContracts
{
    public sealed class ManagerTransportSecurityEditModeTests
    {
        private const BindingFlags NonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private const BindingFlags NonPublicStatic = BindingFlags.Static | BindingFlags.NonPublic;
        private const string ConnectionSecurityFoldoutKey =
            "Unity2Foxglove.FoxgloveManagerEditor.Foldout.ConnectionSecurity";
        private const string CertificateBackendPrefKey =
            "Unity2Foxglove.LocalDevCertificate.Backend";
        private const string OpenSslPathPrefKey =
            "Unity2Foxglove.LocalDevCertificate.OpenSslPath";

        private GameObject _host;
        private FoxgloveManager _manager;

        [SetUp]
        public void SetUp()
        {
            _host = new GameObject(nameof(ManagerTransportSecurityEditModeTests));
            _host.SetActive(false);
            _manager = _host.AddComponent<FoxgloveManager>();
            SetField(_manager, "_startOnEnable", false);
        }

        [TearDown]
        public void TearDown()
        {
            try
            {
                if (_manager != null)
                {
                    if (_manager.IsRunning)
                        _manager.StopServer();
                    InvokeNonPublic(_manager, "EndTerunTransportSession");
                    _manager.Runtime?.Dispose();
                }
            }
            finally
            {
                if (_host != null)
                    Object.DestroyImmediate(_host);
            }
        }

        [Test]
        public void DamagedSerializedTransportIdsSelectNothingAndStayVisibleForRepair()
        {
            const string damaged = "not a provider";
            SetField(_manager, "_terunPublishTransportIds", new[] { "foxglove.websocket", damaged });
            SetField(_manager, "_terunSubscribeTransportId", damaged);

            Assert.That(_manager.ConfiguredTerunPublishTransportIds, Is.Empty);
            Assert.That(_manager.ConfiguredTerunSubscribeTransportId, Is.EqualTo(default(TerunTransportId)));

            using var serialized = new SerializedObject(_manager);
            var shown = typeof(FoxgloveManagerEditor)
                .GetMethod("ReadSerializedStringSet", NonPublicStatic)
                .Invoke(null, new object[] { serialized.FindProperty("_terunPublishTransportIds") });
            Assert.That(shown, Is.EquivalentTo(new[] { "foxglove.websocket", damaged }));
        }

        [Test]
        public void ManagerBrowserOriginDefaultsAndSetupAllowedOriginsUseCanonicalHostedWebUrl()
        {
            Assert.That(GetField<bool>(_manager, "_allowHostedFoxgloveWeb"), Is.True);
            var configuredOrigins = GetField<List<string>>(_manager, "_allowedBrowserOrigins");
            Assert.That(configuredOrigins, Is.Not.Null);
            Assert.That(configuredOrigins.Count, Is.EqualTo(0));

            Assert.That(
                typeof(FoxgloveManager).GetField(
                    "FoxgloveWebAppOrigin",
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance),
                Is.Null);

            InvokeNonPublic(_manager, "EnsureRuntimeCreated");
            var transport = GetField<IFoxgloveTransport>(_manager.Runtime, "_transport");
            var wsBackend = transport as ManagedWsBackend;
            Assert.That(wsBackend, Is.Not.Null);

            configuredOrigins.Add("https://viewer.internal.example:8443/path?query=1");
            InvokeNonPublic(_manager, "SetupAllowedOrigins");
            var originsWithHosted = wsBackend.AllowedOrigins;
            Assert.That(originsWithHosted, Does.Contain(FoxgloveAppUrl.HostedWebBaseUrl));
            Assert.That(originsWithHosted, Does.Contain("https://viewer.internal.example:8443"));

            SetField(_manager, "_allowHostedFoxgloveWeb", false);
            InvokeNonPublic(_manager, "SetupAllowedOrigins");
            var originsWithoutHosted = wsBackend.AllowedOrigins;
            Assert.That(originsWithoutHosted, Does.Not.Contain(FoxgloveAppUrl.HostedWebBaseUrl));
            Assert.That(originsWithoutHosted, Does.Contain("https://viewer.internal.example:8443"));
        }

        [Test]
        public void ManagerTransportFactoryValidationAndRedactedConnectionUrlEnforceSecurityContract()
        {
            var logger = new UnityLogger();
            SetField(_manager, "_host", "127.0.0.1");
            SetField(_manager, "_port", 18765);
            SetField(_manager, "_sharedToken", "super-secret-token");

            SetField(_manager, "_transportMode", FoxgloveTransportMode.WebSocket);
            var ws = (IFoxgloveTransport)InvokeNonPublic(_manager, "CreateTransport", logger);
            Assert.That(ws, Is.TypeOf<ManagedWsBackend>());
            Assert.That((bool)InvokeNonPublic(_manager, "ValidateTransportConfiguration"), Is.True);
            var wsRedacted = (string)InvokeNonPublic(_manager, "BuildConnectionUrl", true);
            Assert.That(wsRedacted, Is.EqualTo("ws://127.0.0.1:18765?token=REDACTED"));
            Assert.That(wsRedacted, Does.Not.Contain("super-secret-token"));

            SetField(_manager, "_transportMode", FoxgloveTransportMode.SecureWebSocket);
            SetField(_manager, "_certificatePfxPath", string.Empty);
            var wss = (IFoxgloveTransport)InvokeNonPublic(_manager, "CreateTransport", logger);
            Assert.That(wss, Is.TypeOf<ManagedWssBackend>());

            LogAssert.Expect(LogType.Error, new Regex(@"SecureWebSocket requires Certificate Pfx Path"));
            Assert.That((bool)InvokeNonPublic(_manager, "ValidateTransportConfiguration"), Is.False);

            SetField(_manager, "_certificatePfxPath", "UserSettings/plan229b-missing-cert-does-not-exist.pfx");
            LogAssert.Expect(LogType.Error, new Regex(@"SecureWebSocket certificate PFX was not found"));
            Assert.That((bool)InvokeNonPublic(_manager, "ValidateTransportConfiguration"), Is.False);

            var wssRedacted = (string)InvokeNonPublic(_manager, "BuildConnectionUrl", true);
            Assert.That(wssRedacted, Is.EqualTo("wss://127.0.0.1:18765?token=REDACTED"));
            Assert.That(wssRedacted, Does.Not.Contain("super-secret-token"));
        }

        [Test]
        public void ManagerEditorSecureVisibilityRootCaDistributorAndBackendPreferenceHonorContract()
        {
            var savedFoldout = SessionState.GetBool(ConnectionSecurityFoldoutKey, false);
            var hadBackendPref = EditorPrefs.HasKey(CertificateBackendPrefKey);
            var savedBackendPref = hadBackendPref ? EditorPrefs.GetString(CertificateBackendPrefKey, string.Empty) : null;
            var hadOpenSslPref = EditorPrefs.HasKey(OpenSslPathPrefKey);
            var savedOpenSslPref = hadOpenSslPref ? EditorPrefs.GetString(OpenSslPathPrefKey, string.Empty) : null;
            var tempRoot = Path.Combine(Path.GetTempPath(), "plan229b_editor_sec_" + Guid.NewGuid().ToString("N"));
            UnityEditor.Editor editor = null;

            try
            {
                Directory.CreateDirectory(tempRoot);
                var fakeRootCaPath = Path.Combine(tempRoot, "rootCA.crt");
                File.WriteAllText(fakeRootCaPath, "-----BEGIN CERTIFICATE-----\nPLAN229B\n-----END CERTIFICATE-----\n");

                // 1. EnsureSecureSettingsVisible expands Connection & Security when SecureWebSocket lacks PFX.
                SessionState.SetBool(ConnectionSecurityFoldoutKey, false);
                SetField(_manager, "_transportMode", FoxgloveTransportMode.SecureWebSocket);
                SetField(_manager, "_certificatePfxPath", string.Empty);

                editor = UnityEditor.Editor.CreateEditor(_manager);
                Assert.That(editor, Is.TypeOf<FoxgloveManagerEditor>());
                Assert.That(GetField<bool>(editor, "_connectionSecurityExpanded"), Is.False);

                InvokeNonPublic(editor, "EnsureSecureSettingsVisible");
                Assert.That(GetField<bool>(editor, "_connectionSecurityExpanded"), Is.True);
                Assert.That(SessionState.GetBool(ConnectionSecurityFoldoutKey, false), Is.True);

                // 2. BuildCertificateGeneratorOptions honors EditorPrefs backend selection.
                EditorPrefs.DeleteKey(CertificateBackendPrefKey);
                EditorPrefs.DeleteKey(OpenSslPathPrefKey);
                var builtInOptions = InvokeNonPublicStatic(
                    typeof(FoxgloveManagerEditor),
                    "BuildCertificateGeneratorOptions");
                Assert.That(builtInOptions, Is.Not.Null);
                Assert.That(GetPropertyValue(builtInOptions, "Backend")?.ToString(), Is.EqualTo("BuiltIn"));

                var expectedOpenSslPath = Path.Combine(tempRoot, "openssl.exe");
                EditorPrefs.SetString(CertificateBackendPrefKey, "OpenSsl");
                EditorPrefs.SetString(OpenSslPathPrefKey, expectedOpenSslPath);
                var openSslOptions = InvokeNonPublicStatic(
                    typeof(FoxgloveManagerEditor),
                    "BuildCertificateGeneratorOptions");
                Assert.That(openSslOptions, Is.Not.Null);
                Assert.That(GetPropertyValue(openSslOptions, "Backend")?.ToString(), Is.EqualTo("OpenSsl"));
                Assert.That(GetPropertyValue(openSslOptions, "OpenSslPath"), Is.EqualTo(expectedOpenSslPath));

                // 3. Editor Root CA distributor starts on loopback and stops on ExitingEditMode.
                var freePort = GetFreeLoopbackPort();
                var startArgs = new object[] { fakeRootCaPath, "127.0.0.1", freePort, null };
                var startMethod = typeof(FoxgloveManagerEditor).GetMethod("StartEditorRootCaDistributor", NonPublicStatic);
                Assert.That(startMethod, Is.Not.Null);
                var started = (bool)startMethod.Invoke(null, startArgs);
                Assert.That(started, Is.True, "StartEditorRootCaDistributor failed: " + startArgs[3]);
                Assert.That(GetStaticField<object>(typeof(FoxgloveManagerEditor), "_editorRootCaDistributor"), Is.Not.Null);

                InvokeNonPublicStatic(
                    typeof(FoxgloveManagerEditor),
                    "OnPlayModeStateChanged",
                    PlayModeStateChange.ExitingEditMode);
                Assert.That(GetStaticField<object>(typeof(FoxgloveManagerEditor), "_editorRootCaDistributor"), Is.Null);
            }
            finally
            {
                InvokeNonPublicStatic(typeof(FoxgloveManagerEditor), "StopEditorRootCaDistributor");
                if (editor != null)
                    Object.DestroyImmediate(editor);

                SessionState.SetBool(ConnectionSecurityFoldoutKey, savedFoldout);
                if (hadBackendPref)
                    EditorPrefs.SetString(CertificateBackendPrefKey, savedBackendPref);
                else
                    EditorPrefs.DeleteKey(CertificateBackendPrefKey);

                if (hadOpenSslPref)
                    EditorPrefs.SetString(OpenSslPathPrefKey, savedOpenSslPref);
                else
                    EditorPrefs.DeleteKey(OpenSslPathPrefKey);

                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
        }

        [Test]
        public void BridgeProviderCreatesMcapDecoderInEditModeWithoutPlayMode()
        {
            Assert.That(Application.isPlaying, Is.False);
            var bridgeProvider = _host.AddComponent<Ros2BridgeTransportProvider>();
            var factory = bridgeProvider.CreateFactory();
            Assert.That(FoxgloveRos2MsgSchemaCatalog.TryGet("foxglove_msgs/msg/Log", out var schemaEntry), Is.True);
            var schema = new McapSchema
            {
                Id = 1,
                Name = schemaEntry.SchemaName,
                Encoding = FoxgloveRos2MsgSchemaCatalog.SchemaEncoding,
                Data = Encoding.UTF8.GetBytes(schemaEntry.Content)
            };
            var channel = new McapChannel
            {
                Id = 1,
                SchemaId = 1,
                Topic = "/editmode/log",
                MessageEncoding = Ros2BridgeMcapCodecs.MessageEncoding
            };

            var decoder = factory.TryCreate(schema, channel);
            Assert.That(decoder, Is.Not.Null);
            var sample = new Foxglove.Log
            {
                Timestamp = Timestamp.FromDateTimeOffset(DateTimeOffset.FromUnixTimeSeconds(1700000000)),
                Level = Foxglove.Log.Types.Level.Info,
                Message = "editmode-decoder"
            };
            var raw = Ros2CdrSerializerRegistry.Serialize("foxglove_msgs/msg/Log", sample);
            var decoded = decoder.Decode(new McapDataLoaderMessage
            {
                ChannelId = 1,
                SchemaId = 1,
                Topic = "/editmode/log",
                MessageEncoding = Ros2BridgeMcapCodecs.MessageEncoding,
                Data = raw
            });
            Assert.That(decoded.Value, Is.InstanceOf<Foxglove.Log>());
            Assert.That(((Foxglove.Log)decoded.Value).Message, Is.EqualTo("editmode-decoder"));
        }

        [Test]
        public void MissingBridgeMessageCodecFailsClosedReturnsEmptyFactoriesAndWarnsOnce()
        {
            var codecType = typeof(Ros2BridgeTransportProvider).Assembly
                .GetType("Unity2Foxglove.Ros2Bridge.Ros2BridgeMessageCodec", throwOnError: true);
            var currentField = codecType.GetField("_current", NonPublicStatic);
            var warnedField = codecType.GetField("_missingCodecWarningLogged", NonPublicStatic);
            Assert.That(currentField, Is.Not.Null);
            Assert.That(warnedField, Is.Not.Null);

            var previousCodec = currentField.GetValue(null);
            var previousWarned = warnedField.GetValue(null);
            var warningCount = 0;
            void OnLog(string message, string stackTrace, LogType type)
            {
                if (type == LogType.Warning && message.Contains("ROS2 Bridge generated message codec is not registered"))
                    warningCount++;
            }

            Application.logMessageReceived += OnLog;
            try
            {
                currentField.SetValue(null, null);
                warnedField.SetValue(null, 0);

                var tryEncode = codecType.GetMethod("TryEncodeProtobuf", NonPublicStatic);
                var createFactories = codecType.GetMethod("CreateMcapDecoderFactories", NonPublicStatic);
                var args = new object[] { "foxglove.Log", new Foxglove.Log(), null, null, null };
                var encoded = (bool)tryEncode.Invoke(null, args);
                Assert.That(encoded, Is.False);
                Assert.That(string.IsNullOrWhiteSpace((string)args[4]), Is.False);

                var encodedAgain = (bool)tryEncode.Invoke(null, new object[] { "foxglove.Log", new Foxglove.Log(), null, null, null });
                Assert.That(encodedAgain, Is.False);
                var factories = (IReadOnlyList<IMcapMessageDecoderFactory>)createFactories.Invoke(null, null);
                Assert.That(factories, Is.Empty);
                Assert.That(warningCount, Is.EqualTo(1));
            }
            finally
            {
                Application.logMessageReceived -= OnLog;
                currentField.SetValue(null, previousCodec);
                warnedField.SetValue(null, previousWarned);
            }
        }

        [Test]
        public void Ros2BridgeProviderAndManagerOrdinaryPublishFailClosedWithoutThrowing()
        {
            _host.SetActive(true);
            var bridgeProvider = _host.AddComponent<Ros2BridgeTransportProvider>();
            SetField(bridgeProvider, "_host", "127.0.0.1");
            SetField(bridgeProvider, "_port", GetFreeLoopbackPort());
            SetField(bridgeProvider, "_autoConnect", true);

            // 1. Ros2BridgeTransportProvider.TryMap fails closed with a bounded reason on unsupported value.
            var unsupportedRequest = new TerunOrdinaryPayloadRequest(
                stablePublisherId: "pub-1",
                topic: "/plan229b/unsupported",
                logicalSchemaName: "custom.UnknownType",
                value: new object(),
                logTimeNs: 1000UL,
                sequence: 1UL,
                deliveryPolicy: TerunDeliveryPolicy.ProviderDefault);
            Assert.That(bridgeProvider.TryMap(in unsupportedRequest, out _, out var unsupportedReason), Is.False);
            Assert.That(string.IsNullOrWhiteSpace(unsupportedReason), Is.False);

            // 2. Capture Bridge session and verify Session.Publish classifies invalid wire contracts without throwing.
            _manager.ConfigureTerunTransports(
                new[] { Ros2BridgeTransportProvider.ProviderId },
                subscriptionsEnabled: false,
                subscribeTransportId: string.Empty);
            Assert.That((bool)InvokeNonPublic(_manager, "BeginTerunTransportSessionIfNeeded"), Is.True);

            var bridgeSession = _manager.ActiveTerunTransportSession.PublishTransports
                .Single(s => s.Id.Value == Ros2BridgeTransportProvider.ProviderId);
            var invalidRoute = new TerunTransportPublishRoute(
                stableMemberId: "pub-1",
                topic: "/plan229b/invalid_wire",
                logicalSchemaName: "std_msgs/msg/String",
                payload: new byte[] { 0xFF },
                logTimeNs: 2000UL,
                sequence: 1UL,
                deliveryPolicy: TerunDeliveryPolicy.ProviderDefault,
                messageEncoding: "cdr",
                schemaEncoding: "ros2msg");
            var invalidResult = bridgeSession.Publish(in invalidRoute);
            Assert.That(
                invalidResult.State == TerunTransportRouteResultState.Rejected
                || invalidResult.State == TerunTransportRouteResultState.Failed
                || invalidResult.State == TerunTransportRouteResultState.Unavailable,
                Is.True,
                "Expected non-throwing rejected/failed/unavailable state, got: " + invalidResult.State);

            InvokeNonPublic(_manager, "EndTerunTransportSession");

            // 3. FoxgloveManager.PublishOrdinaryTransport converts mapping rejection and throwing Publish to results.
            var customProvider = new RejectAndThrowOrdinaryProvider("plan229b.custom.ordinary");
            Assert.That(
                _manager.RegisterTerunTransportProvider(customProvider),
                Is.EqualTo(TerunTransportRegistrationResult.Added));
            try
            {
                _manager.ConfigureTerunTransports(
                    new[] { customProvider.Id.Value },
                    subscriptionsEnabled: false,
                    subscribeTransportId: string.Empty);
                Assert.That((bool)InvokeNonPublic(_manager, "BeginTerunTransportSessionIfNeeded"), Is.True);

                customProvider.RejectMapping = true;
                var rejected = _manager.PublishOrdinaryTransport(customProvider.Id.Value, in unsupportedRequest);
                Assert.That(rejected.State, Is.EqualTo(TerunTransportRouteResultState.Rejected));
                Assert.That(rejected.Reason, Does.Contain("injected-mapping-rejection"));

                customProvider.RejectMapping = false;
                customProvider.ThrowOnPublish = true;
                var failed = _manager.PublishOrdinaryTransport(customProvider.Id.Value, in unsupportedRequest);
                Assert.That(failed.State, Is.EqualTo(TerunTransportRouteResultState.Failed));
                Assert.That(failed.Reason, Does.Contain("injected-publish-exception"));
            }
            finally
            {
                InvokeNonPublic(_manager, "EndTerunTransportSession");
                _manager.UnregisterTerunTransportProvider(customProvider);
            }
        }

        [Test]
        public void FoxgloveRuntimeLogsNonFatalWarningWhenProtobufSchemaRegistrationThrows()
        {
            var setupType = Type.GetType("Foxglove.Schemas.ProtobufSchemasSetup, Unity.FoxgloveSDK.Proto", throwOnError: false);
            Assert.That(
                setupType,
                Is.Not.Null,
                "Unity.FoxgloveSDK.Proto assembly must be loaded in Unity EditMode so protobuf registration failure is exercised.");

            var logger = new CapturingEditModeLogger();
            using var transport = new PassiveEditModeTransport();
            var throwingRegistry = new ThrowingEditModeProtobufSchemaRegistry();

            using var runtime = new FoxgloveRuntime(transport, new SystemClock(), throwingRegistry, logger);
            Assert.That(runtime, Is.Not.Null);
            Assert.That(
                logger.Warnings.Any(warning =>
                    warning.IndexOf("protobuf", StringComparison.OrdinalIgnoreCase) >= 0
                    && warning.IndexOf("injected-editmode-schema-failure", StringComparison.Ordinal) >= 0),
                Is.True,
                "Expected non-fatal protobuf registration warning, got: " + string.Join(" | ", logger.Warnings));
        }

        private static int GetFreeLoopbackPort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                return ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            finally
            {
                listener.Stop();
            }
        }

        private static void SetField(object target, string name, object value)
        {
            var field = FindField(target.GetType(), name);
            Assert.That(field, Is.Not.Null, "Missing field: " + name);
            field.SetValue(target, value);
        }

        private static T GetField<T>(object target, string name)
        {
            var field = FindField(target.GetType(), name);
            Assert.That(field, Is.Not.Null, "Missing field: " + name);
            return (T)field.GetValue(target);
        }

        private static T GetStaticField<T>(Type type, string name)
        {
            var field = type.GetField(name, NonPublicStatic);
            Assert.That(field, Is.Not.Null, "Missing static field: " + name);
            return (T)field.GetValue(null);
        }

        private static FieldInfo FindField(Type type, string name)
        {
            while (type != null)
            {
                var field = type.GetField(name, NonPublicInstance);
                if (field != null)
                    return field;
                type = type.BaseType;
            }

            return null;
        }

        private static object InvokeNonPublic(object target, string methodName, params object[] args)
        {
            var method = target.GetType().GetMethod(methodName, NonPublicInstance);
            Assert.That(method, Is.Not.Null, "Missing method: " + methodName);
            return method.Invoke(target, args);
        }

        private static object GetPropertyValue(object target, string name)
        {
            var property = target.GetType().GetProperty(
                name,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(property, Is.Not.Null, "Missing property: " + name);
            return property.GetValue(target);
        }

        private static object InvokeNonPublicStatic(Type type, string methodName, params object[] args)
        {
            var method = type.GetMethod(methodName, NonPublicStatic);
            Assert.That(method, Is.Not.Null, "Missing static method: " + methodName);
            return method.Invoke(null, args);
        }

        private sealed class RejectAndThrowOrdinaryProvider : ITerunTransportProvider
        {
            private readonly TerunTransportId _id;

            internal RejectAndThrowOrdinaryProvider(string id)
            {
                _id = new TerunTransportId(id);
            }

            internal TerunTransportId Id => _id;
            internal bool RejectMapping { get; set; }
            internal bool ThrowOnPublish { get; set; }

            TerunTransportId ITerunTransportProvider.Id => _id;
            TerunTransportCapabilities ITerunTransportProvider.Capabilities => TerunTransportCapabilities.Publish;
            TerunTransportLifecycleState ITerunTransportProvider.LifecycleState => TerunTransportLifecycleState.Available;

            bool ITerunTransportProvider.TryCaptureSession(
                ulong generation,
                out ITerunTransportSession session,
                out string reason)
            {
                session = new CustomOrdinarySession(this, generation);
                reason = string.Empty;
                return true;
            }

            private sealed class CustomOrdinarySession :
                ITerunTransportSession,
                ITerunOrdinaryPayloadMapper
            {
                private readonly RejectAndThrowOrdinaryProvider _owner;
                private readonly ulong _generation;

                internal CustomOrdinarySession(RejectAndThrowOrdinaryProvider owner, ulong generation)
                {
                    _owner = owner;
                    _generation = generation;
                }

                TerunTransportId ITerunTransportSession.Id => _owner._id;
                TerunTransportCapabilities ITerunTransportSession.Capabilities => TerunTransportCapabilities.Publish;
                ulong ITerunTransportSession.Generation => _generation;
                string ITerunOrdinaryPayloadMapper.StableMapperId => _owner._id.Value + "/mapper";

                bool ITerunOrdinaryPayloadMapper.TryMap(
                    in TerunOrdinaryPayloadRequest request,
                    out TerunOrdinaryPayloadContribution contribution,
                    out string reason)
                {
                    if (_owner.RejectMapping)
                    {
                        contribution = default;
                        reason = "injected-mapping-rejection";
                        return false;
                    }

                    contribution = new TerunOrdinaryPayloadContribution(
                        "plan229b.Mapped",
                        new byte[] { 1, 2, 3 },
                        "json",
                        "jsonschema");
                    reason = string.Empty;
                    return true;
                }

                TerunTransportPublishResult ITerunTransportSession.Publish(in TerunTransportPublishRoute route)
                {
                    if (_owner.ThrowOnPublish)
                        throw new InvalidOperationException("injected-publish-exception");
                    return TerunTransportPublishResult.Accepted();
                }

                TerunTransportSubscribeResult ITerunTransportSession.Subscribe(in TerunTransportSubscribeRoute route)
                {
                    return TerunTransportSubscribeResult.Unavailable("publish-only-test-provider");
                }

                void IDisposable.Dispose()
                {
                }
            }
        }
        private sealed class CapturingEditModeLogger : IFoxgloveLogger
        {
            internal List<string> Warnings { get; } = new List<string>();
            internal List<string> Errors { get; } = new List<string>();

            void IFoxgloveLogger.LogWarning(string message) => Warnings.Add(message ?? string.Empty);
            void IFoxgloveLogger.LogError(string message) => Errors.Add(message ?? string.Empty);
        }

        private sealed class PassiveEditModeTransport : IFoxgloveTransport
        {
            private bool _isRunning;
            bool IFoxgloveTransport.IsRunning => _isRunning;
            event Action<uint> IFoxgloveTransport.OnClientConnected { add { } remove { } }
            event Action<uint> IFoxgloveTransport.OnClientDisconnected { add { } remove { } }
            event Action<uint, string> IFoxgloveTransport.OnTextReceived { add { } remove { } }
            event Action<uint, byte[]> IFoxgloveTransport.OnBinaryReceived { add { } remove { } }

            void IFoxgloveTransport.Start(string host, int port) => _isRunning = true;
            void IFoxgloveTransport.Stop() => _isRunning = false;
            void IDisposable.Dispose() { }
            void IFoxgloveTransport.BroadcastText(string json) { }
            void IFoxgloveTransport.BroadcastBinary(byte[] data) { }
            void IFoxgloveTransport.SendText(uint clientId, string json) { }
            void IFoxgloveTransport.SendBinary(uint clientId, byte[] data) { }
        }

        private sealed class ThrowingEditModeProtobufSchemaRegistry : ISchemaRegistry
        {
            void ISchemaRegistry.Register(SchemaEntry entry)
            {
                if (string.Equals(entry.Encoding, "protobuf", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("injected-editmode-schema-failure");
            }

            bool ISchemaRegistry.TryGetSchema(string schemaName, out SchemaEntry entry)
            {
                entry = default;
                return false;
            }
        }
    }
}
