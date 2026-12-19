using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Unity2Foxglove.Tests.PlayMode
{
    [Category("Plan230ReplayAdapterBehavior")]
    public sealed class Plan230ReplayAdapterBehaviorTests
    {
        private GameObject _root;
        private FoxgloveReplayObjectAdapter _adapter;
        private Action<ReplayMessageContext> _receive;
        private Action<ReplayBatchContext> _complete;
        private readonly List<(LogType Type, string Message)> _logs = new();
        private ulong _time;

        [SetUp]
        public void StartAdapter()
        {
            Application.logMessageReceived += CaptureLog;
            _root = new GameObject("Plan230 replay adapter contract");
            _adapter = _root.AddComponent<FoxgloveReplayObjectAdapter>();
            _receive = (Action<ReplayMessageContext>)typeof(FoxgloveReplayObjectAdapter)
                .GetMethod("OnReplayMessage", BindingFlags.Instance | BindingFlags.NonPublic)
                .CreateDelegate(typeof(Action<ReplayMessageContext>), _adapter);
            _complete = (Action<ReplayBatchContext>)typeof(FoxgloveReplayObjectAdapter)
                .GetMethod("OnReplayBatchCompleted", BindingFlags.Instance | BindingFlags.NonPublic)
                .CreateDelegate(typeof(Action<ReplayBatchContext>), _adapter);
            _time = 1;
        }

        [TearDown]
        public void ReleaseAdapter()
        {
            Application.logMessageReceived -= CaptureLog;
            if (_root != null)
                Object.DestroyImmediate(_root);
        }

        [Test]
        public void MissingFrameAndEntityWarningsAreCachedUntilSessionChanges()
        {
            DeliverJson("foxglove.FrameTransform", "/tf", "{\"child_frame_id\":\"plan230_missing_frame\",\"translation\":{\"x\":1}}", 1, 10);
            DeliverJson("foxglove.FrameTransform", "/tf", "{\"child_frame_id\":\"plan230_missing_frame\",\"translation\":{\"x\":2}}", 1, 10);
            DeliverJson("foxglove.SceneUpdate", "/scene", "{\"entities\":[{\"id\":\"plan230_missing_entity\",\"cubes\":[{\"size\":{\"x\":1,\"y\":1,\"z\":1}}]}]}", 2, 10);
            DeliverJson("foxglove.SceneUpdate", "/scene", "{\"entities\":[{\"id\":\"plan230_missing_entity\",\"cubes\":[{\"size\":{\"x\":2,\"y\":2,\"z\":2}}]}]}", 2, 10);

            Assert.That(CountWarnings("No Transform found for frame_id 'plan230_missing_frame'"), Is.EqualTo(1));
            Assert.That(CountWarnings("No Transform found for entity_id 'plan230_missing_entity'"), Is.EqualTo(1));

            var frame = new GameObject("plan230_missing_frame");
            var entity = new GameObject("plan230_missing_entity");
            try
            {
                DeliverJson("foxglove.FrameTransform", "/tf", "{\"child_frame_id\":\"plan230_missing_frame\",\"translation\":{\"x\":3}}", 1, 10);
                DeliverJson("foxglove.SceneUpdate", "/scene", "{\"entities\":[{\"id\":\"plan230_missing_entity\",\"cubes\":[{\"size\":{\"x\":3,\"y\":3,\"z\":3}}]}]}", 2, 10);

                Assert.That(frame.transform.localPosition, Is.EqualTo(Vector3.zero));
                Assert.That(entity.transform.localScale, Is.EqualTo(Vector3.one));

                DeliverJson("foxglove.FrameTransform", "/tf", "{\"child_frame_id\":\"plan230_missing_frame\",\"translation\":{\"x\":4}}", 1, 11);
                DeliverJson("foxglove.SceneUpdate", "/scene", "{\"entities\":[{\"id\":\"plan230_missing_entity\",\"cubes\":[{\"size\":{\"x\":4,\"y\":4,\"z\":4}}]}]}", 2, 11);

                Assert.That(frame.transform.localPosition.x, Is.EqualTo(4f));
                Assert.That(entity.transform.localScale, Is.EqualTo(new Vector3(4f, 4f, 4f)));
            }
            finally
            {
                Object.DestroyImmediate(frame);
                Object.DestroyImmediate(entity);
            }
        }

        [Test]
        public void DestroyedHeldSceneTargetIsDroppedAtBatchBoundary()
        {
            var target = new GameObject("plan230_held_entity");
            var liveTarget = new GameObject("plan230_held_entity_live");
            try
            {
                DeliverJson("foxglove.SceneUpdate", "/scene", "{\"entities\":[{\"id\":\"plan230_held_entity\",\"cubes\":[{\"pose\":{\"position\":{\"x\":2}}}]},{\"id\":\"plan230_held_entity_live\",\"cubes\":[{\"pose\":{\"position\":{\"x\":2}}}]}]}", 7, 20);
                Object.DestroyImmediate(target);
                _complete(new ReplayBatchContext(20, 0, 1, "Snapshot", 20));
                Assert.That(liveTarget.transform.localPosition.x, Is.EqualTo(2f));
                Assert.That(CountWarnings("held_entity"), Is.EqualTo(0));
            }
            finally
            {
                if (target != null)
                    Object.DestroyImmediate(target);
                if (liveTarget != null)
                    Object.DestroyImmediate(liveTarget);
            }
        }

        [Test]
        public void ContentionDiagnosticsExposeSourcesWithoutEmittingDisabledTrace()
        {
            var target = new GameObject("plan230_contention_frame");
            try
            {
                DeliverJson("foxglove.FrameTransform", "/tf", "{\"child_frame_id\":\"plan230_contention_frame\",\"translation\":{\"x\":1}}", 1, 30);
                DeliverJson("foxglove.SceneUpdate", "/scene", "{\"entities\":[{\"id\":\"plan230_contention_frame\",\"cubes\":[{\"pose\":{\"position\":{\"x\":2}}}]}]}", 2, 30);

                Assert.That(CountLogs("Pose ownership contention skipped"), Is.EqualTo(1));
                Assert.That(CountLogs("Pose ownership contention skipped", LogType.Log), Is.EqualTo(1));
                Assert.That(CountLogs("Pose ownership contention skipped", LogType.Warning), Is.EqualTo(0));
                Assert.That(CountLogs("topic='/scene'"), Is.EqualTo(1));
                Assert.That(CountLogs("schema='foxglove.SceneUpdate'"), Is.EqualTo(1));
                Assert.That(CountLogs("[Foxglove Replay Pose Trace]"), Is.EqualTo(0));
            }
            finally
            {
                Object.DestroyImmediate(target);
            }
        }

        private void DeliverJson(string schema, string topic, string json, ushort channelId, ulong sessionId)
        {
            _receive(new ReplayMessageContext(
                channelId,
                topic,
                "json",
                schema,
                "json",
                _time++,
                1,
                Encoding.UTF8.GetBytes(json),
                sessionId));
        }

        private int CountWarnings(string text)
            => CountLogs(text, LogType.Warning);

        private int CountLogs(string text, LogType? type = null)
        {
            var count = 0;
            foreach (var log in _logs)
            {
                if ((!type.HasValue || log.Type == type.Value)
                    && log.Message.Contains(text, StringComparison.Ordinal))
                    count++;
            }

            return count;
        }

        private void CaptureLog(string condition, string stackTrace, LogType type)
            => _logs.Add((type, condition ?? string.Empty));
    }
}
