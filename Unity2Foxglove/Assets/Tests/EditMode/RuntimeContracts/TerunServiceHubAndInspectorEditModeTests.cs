// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Assets/Tests/EditMode/RuntimeContracts
// Purpose: Unity EditMode behavioral contract tests for FoxgloveServiceHub registration/lifecycle/CallLocal,
// FoxgloveManagerEditor service list formatting, and FoxgloveLogHub live-before-sink dispatch order.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Protocol;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Unity2Foxglove.Tests.EditMode.RuntimeContracts
{
    public sealed class TerunServiceHubAndInspectorEditModeTests
    {
        private const BindingFlags NonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private const BindingFlags NonPublicStatic = BindingFlags.Static | BindingFlags.NonPublic;

        private readonly List<GameObject> _createdObjects = new List<GameObject>();
        private readonly List<(LogType Type, string Message)> _logs = new List<(LogType, string)>();
        private FoxgloveManager _manager;
        private FoxgloveServiceHub _serviceHub;
        private FoxgloveLogHub _logHub;

        [SetUp]
        public void SetUp()
        {
            _logs.Clear();
            Application.logMessageReceived += CaptureLog;
            InvokeNonPublicStatic(typeof(FoxgloveServiceHub), "ResetStaticState");
            InvokeNonPublicStatic(typeof(FoxgloveLogHub), "ResetStaticState");

            var managerGo = CreateObject("RuntimeContract_Manager", active: false);
            _manager = managerGo.AddComponent<FoxgloveManager>();
            SetField(_manager, "_startOnEnable", false);
            SetField(_manager, "_host", "127.0.0.1");
            SetField(_manager, "_port", GetFreeLoopbackPort());
            _manager.StartServer();
            Assert.That(_manager.IsRunning, Is.True);
        }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= CaptureLog;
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
                for (var i = _createdObjects.Count - 1; i >= 0; i--)
                {
                    if (_createdObjects[i] != null)
                        Object.DestroyImmediate(_createdObjects[i]);
                }
                _createdObjects.Clear();
                InvokeNonPublicStatic(typeof(FoxgloveServiceHub), "ResetStaticState");
                InvokeNonPublicStatic(typeof(FoxgloveLogHub), "ResetStaticState");
            }
        }

        [Test]
        public void ServiceHubRegistersJsonEncodingRejectsDuplicatesParksDisabledAndRestartsCleanly()
        {
            var hubGo = CreateObject("RuntimeContract_ServiceHub", active: true);
            _serviceHub = hubGo.AddComponent<FoxgloveServiceHub>();
            SetField(_serviceHub, "_manager", _manager);
            SetField(_serviceHub, "_enableFallbackSceneScan", false);
            SetStaticField(typeof(FoxgloveServiceHub), "_instance", _serviceHub);

            const string reqSchema = "{\"type\":\"object\",\"properties\":{\"ping\":{\"type\":\"integer\"}}}";
            const string respSchema = "{\"type\":\"object\",\"properties\":{\"pong\":{\"type\":\"integer\"}}}";

            var primaryGo = CreateObject("PrimaryServiceSource", active: true);
            var primary = primaryGo.AddComponent<TestServiceSourceBehaviour>();
            primary.Configure(
                new FoxgloveGeneratedServiceDescriptor(
                    name: "/plan229b/echo",
                    type: "plan229b.Echo",
                    description: "Echo service",
                    requestSchemaName: "plan229b.EchoReq",
                    responseSchemaName: "plan229b.EchoResp",
                    requestSchema: reqSchema,
                    responseSchema: respSchema,
                    handler: req => new JObject { ["pong"] = req?["ping"] ?? 0 }));

            FoxgloveServiceHub.RegisterSource(primary);
            InvokeNonPublic(_serviceHub, "Update");

            var snapshots = _serviceHub.GetRegisteredServiceSnapshots();
            Assert.That(snapshots.Count, Is.EqualTo(1));
            var echoSnapshot = snapshots[0];
            Assert.That(echoSnapshot.Name, Is.EqualTo("/plan229b/echo"));
            Assert.That(echoSnapshot.RequestSchemaName, Is.EqualTo("plan229b.EchoReq"));
            Assert.That(echoSnapshot.ResponseSchemaName, Is.EqualTo("plan229b.EchoResp"));
            Assert.That(echoSnapshot.ServiceId, Is.GreaterThan(0u));

            // Verify advertised service descriptor uses "json" (not "jsonschema") and forwards schemas.
            var serviceRegistry = GetField<FoxgloveServiceRegistry>(_manager.Runtime.Session, "_services");
            Assert.That(serviceRegistry.TryGet(echoSnapshot.ServiceId, out var registeredDescriptor), Is.True);
            Assert.That(registeredDescriptor.Request.Encoding, Is.EqualTo("json"));
            Assert.That(registeredDescriptor.Response.Encoding, Is.EqualTo("json"));
            Assert.That(registeredDescriptor.Request.Schema, Is.EqualTo(reqSchema));
            Assert.That(registeredDescriptor.Response.Schema, Is.EqualTo(respSchema));

            // Duplicate generated service name from a second source is rejected with warning.
            var dupGo = CreateObject("DuplicateServiceSource", active: true);
            var duplicate = dupGo.AddComponent<TestServiceSourceBehaviour>();
            duplicate.Configure(
                new FoxgloveGeneratedServiceDescriptor(
                    name: "/plan229b/echo",
                    type: "plan229b.EchoDup",
                    description: "Duplicate echo",
                    requestSchemaName: "plan229b.EchoReq",
                    responseSchemaName: "plan229b.EchoResp",
                    handler: _ => new JObject()));

            FoxgloveServiceHub.RegisterSource(duplicate);
            InvokeNonPublic(_serviceHub, "Update");
            Assert.That(_serviceHub.GetRegisteredServiceSnapshots().Count, Is.EqualTo(1));
            Assert.That(
                _logs.Any(e => e.Type == LogType.Warning && e.Message.Contains("duplicate generated service name")),
                Is.True);
            FoxgloveServiceHub.UnregisterSource(duplicate);

            // Disabling the MonoBehaviour source unregisters it and parks it until re-enabled.
            primary.enabled = false;
            InvokeNonPublic(_serviceHub, "Update");
            Assert.That(_serviceHub.GetRegisteredServiceSnapshots().Count, Is.EqualTo(0));
            var parked = GetField<List<IFoxgloveServiceSource>>(_serviceHub, "_temporarilyUnavailableSources");
            Assert.That(parked.Contains(primary), Is.True);

            // Pumping Update while still disabled keeps it unregistered and parked.
            InvokeNonPublic(_serviceHub, "Update");
            Assert.That(_serviceHub.GetRegisteredServiceSnapshots().Count, Is.EqualTo(0));
            Assert.That(parked.Contains(primary), Is.True);

            // A destroyed parked source is discarded cleanly on Update.
            var transientGo = CreateObject("DestroyedParkedSource", active: true);
            var transient = transientGo.AddComponent<TestServiceSourceBehaviour>();
            transient.Configure(
                new FoxgloveGeneratedServiceDescriptor(
                    name: "/plan229b/transient",
                    type: "plan229b.Transient",
                    description: "Transient",
                    requestSchemaName: "req",
                    responseSchemaName: "resp",
                    handler: _ => new JObject()));
            FoxgloveServiceHub.RegisterSource(transient);
            InvokeNonPublic(_serviceHub, "Update");
            Assert.That(_serviceHub.GetRegisteredServiceSnapshots().Single().Name, Is.EqualTo("/plan229b/transient"));

            transient.enabled = false;
            InvokeNonPublic(_serviceHub, "Update");
            Assert.That(_serviceHub.GetRegisteredServiceSnapshots(), Is.Empty);
            Assert.That(parked.Contains(transient), Is.True);
            Object.DestroyImmediate(transientGo);
            InvokeNonPublic(_serviceHub, "Update");
            Assert.That(parked.Contains(transient), Is.False);

            // Re-enabling primary restores registration and removes it from parked list.
            primary.enabled = true;
            InvokeNonPublic(_serviceHub, "Update");
            Assert.That(_serviceHub.GetRegisteredServiceSnapshots().Count, Is.EqualTo(1));
            Assert.That(parked.Contains(primary), Is.False);

            // Manager stop suspends registrations into parked list; restart re-registers live sources.
            _manager.StopServer();
            InvokeNonPublic(_serviceHub, "Update");
            Assert.That(_serviceHub.GetRegisteredServiceSnapshots().Count, Is.EqualTo(0));
            Assert.That(parked.Contains(primary), Is.True);

            SetField(_manager, "_port", GetFreeLoopbackPort());
            _manager.StartServer();
            InvokeNonPublic(_serviceHub, "Update");
            Assert.That(_serviceHub.GetRegisteredServiceSnapshots().Count, Is.EqualTo(1));
            Assert.That(_serviceHub.GetRegisteredServiceSnapshots()[0].Name, Is.EqualTo("/plan229b/echo"));
        }

        [Test]
        public void ServiceHubCallLocalAndManagerEditorBuildServiceListTextEnforceContracts()
        {
            var hubGo = CreateObject("RuntimeContract_ServiceHubLocal", active: true);
            _serviceHub = hubGo.AddComponent<FoxgloveServiceHub>();
            SetField(_serviceHub, "_manager", _manager);
            SetField(_serviceHub, "_enableFallbackSceneScan", false);
            SetStaticField(typeof(FoxgloveServiceHub), "_instance", _serviceHub);

            var srcGo = CreateObject("LocalCallSource", active: true);
            var src = srcGo.AddComponent<TestServiceSourceBehaviour>();
            src.Configure(
                new FoxgloveGeneratedServiceDescriptor(
                    name: "/plan229b/add_one",
                    type: "plan229b.AddOne",
                    description: "Adds one",
                    requestSchemaName: "plan229b.IntReq",
                    responseSchemaName: "plan229b.IntResp",
                    handler: req => new JObject { ["result"] = (req?["value"]?.Value<int>() ?? 0) + 1 }));

            FoxgloveServiceHub.RegisterSource(src);
            InvokeNonPublic(_serviceHub, "Update");

            var ok = _serviceHub.CallLocal(
                "/plan229b/add_one",
                new JObject { ["value"] = 41 },
                TimeSpan.FromSeconds(1));
            Assert.That(ok.Status, Is.EqualTo(FoxgloveLocalServiceCallStatus.Succeeded));
            Assert.That(ok.Response?["result"]?.Value<int>(), Is.EqualTo(42));

            var missing = _serviceHub.CallLocal(
                "/plan229b/nonexistent",
                new JObject(),
                TimeSpan.FromSeconds(1));
            Assert.That(missing.Status, Is.EqualTo(FoxgloveLocalServiceCallStatus.MissingService));

            var snapshots = _serviceHub.GetRegisteredServiceSnapshots();
            var listText = (string)InvokeNonPublicStatic(
                typeof(FoxgloveManagerEditor),
                "BuildServiceListText",
                snapshots);
            Assert.That(listText, Does.Contain("/plan229b/add_one"));
            Assert.That(listText, Does.Contain(" | Source: LocalCallSource (TestServiceSourceBehaviour)"));
            Assert.That(listText, Does.Contain(" | Request: plan229b.IntReq"));
            Assert.That(listText, Does.Contain(" | Response: plan229b.IntResp"));
            Assert.That(listText, Does.Contain(" | Service Id: " + snapshots[0].ServiceId));
        }

        [Test]
        public void LogHubDispatchesLivePublishBeforeTopicSinksOnlyWhenRouterHasSinks()
        {
            var hubGo = CreateObject("RuntimeContract_LogHub", active: true);
            _logHub = hubGo.AddComponent<FoxgloveLogHub>();
            SetField(_logHub, "_manager", _manager);
            SetField(_logHub, "_enableFallbackSceneScan", false);
            SetStaticField(typeof(FoxgloveLogHub), "_instance", _logHub);

            var calls = new List<string>();
            var source = new RecordingLogAndSinkSource("/plan229b/sink_order", calls);
            var sink = new NoopTopicSink("plan229b-noop-sink");

            try
            {
                // 1. No sinks registered -> live publish runs, sink dispatch is skipped.
                Assert.That(_logHub.TopicSinkRouter.HasSinks, Is.False);
                Assert.That(FoxgloveLogHub.Trigger(source, 0), Is.True);
                Assert.That(calls, Is.EqualTo(new[] { "LivePublish" }));

                // 2. Sink registered -> live publish runs strictly BEFORE PublishToSinks.
                calls.Clear();
                _logHub.TopicSinkRouter.AddSink(sink);
                Assert.That(_logHub.TopicSinkRouter.HasSinks, Is.True);
                Assert.That(FoxgloveLogHub.Trigger(source, 0), Is.True);
                Assert.That(calls, Is.EqualTo(new[] { "LivePublish", "PublishToSinks" }));
            }
            finally
            {
                _logHub.TopicSinkRouter.RemoveSink(sink);
                FoxgloveLogHub.UnregisterSource(source);
            }
        }

        private GameObject CreateObject(string name, bool active)
        {
            var go = new GameObject(name);
            go.SetActive(active);
            _createdObjects.Add(go);
            return go;
        }

        private void CaptureLog(string condition, string stackTrace, LogType type)
        {
            _logs.Add((type, condition ?? string.Empty));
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

        private static void SetStaticField(Type type, string name, object value)
        {
            var field = type.GetField(name, NonPublicStatic);
            Assert.That(field, Is.Not.Null, "Missing static field: " + name);
            field.SetValue(null, value);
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

        private static object InvokeNonPublicStatic(Type type, string methodName, params object[] args)
        {
            var method = type.GetMethod(methodName, NonPublicStatic);
            Assert.That(method, Is.Not.Null, "Missing static method: " + methodName);
            return method.Invoke(null, args);
        }

        private sealed class TestServiceSourceBehaviour : MonoBehaviour, IFoxgloveServiceSource
        {
            private IReadOnlyList<FoxgloveGeneratedServiceDescriptor> _descriptors =
                Array.Empty<FoxgloveGeneratedServiceDescriptor>();

            internal void Configure(params FoxgloveGeneratedServiceDescriptor[] descriptors)
            {
                _descriptors = descriptors ?? Array.Empty<FoxgloveGeneratedServiceDescriptor>();
            }

            IReadOnlyList<FoxgloveGeneratedServiceDescriptor> IFoxgloveServiceSource.FoxgloveServices => _descriptors;
        }

        private sealed class RecordingLogAndSinkSource :
            IFoxgloveLogSource,
            IFoxgloveTopicSinkSource
        {
            private readonly FoxgloveLogTopicInfo _topic;
            private readonly List<string> _calls;

            internal RecordingLogAndSinkSource(string topic, List<string> calls)
            {
                _topic = new FoxgloveLogTopicInfo(
                    topic: topic,
                    hz: 0f,
                    policy: TerunPolicy.Trigger,
                    tolerance: 0f,
                    flow: TerunFlow.Publish,
                    publishTransportIds: new[] { FoxgloveWebSocketTransport.Id },
                    subscribeTransportId: null,
                    declaredEncoding: TerunEncoding.JSON,
                    hasExplicitEncoding: true,
                    deliveryPolicy: TerunDeliveryPolicy.ProviderDefault,
                    hasExplicitDeliveryPolicy: false,
                    hasExplicitHz: false);
                _calls = calls;
            }

            int IFoxgloveLogSource.FoxgloveLog_TopicCount => 1;
            FoxgloveLogTopicInfo IFoxgloveLogSource.FoxgloveLog_GetTopic(int index) => _topic;

            void IFoxgloveLogSource.FoxgloveLog_Publish(int topicIndex, FoxgloveManager manager, ulong nowNs)
            {
                _calls.Add("LivePublish");
            }

            void IFoxgloveTopicSinkSource.FoxgloveLog_PublishToSinks(int topicIndex, TerunTopicSinkRouter router, ulong nowNs)
            {
                _calls.Add("PublishToSinks");
            }
        }

        private sealed class NoopTopicSink : ITerunTopicSink
        {
            private readonly string _name;

            internal NoopTopicSink(string name)
            {
                _name = name;
            }

            string ITerunTopicSink.Name => _name;
            TerunTopicSinkCapabilities ITerunTopicSink.Capabilities => TerunTopicSinkCapabilities.None;
            void ITerunTopicSink.Register(TerunTopicContract contract) { }
            void ITerunTopicSink.Publish(TerunTopicContract contract, ulong timestampNs, byte[] payload, string origin) { }
            void ITerunTopicSink.Flush() { }
            void IDisposable.Dispose() { }
        }
    }
}
