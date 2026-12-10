using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Unity2Foxglove.Tests.PlayMode
{
    internal sealed class ReplayPoseFixture
    {
        private const string CursorTokenVariable = FoxgloveManager.ReplayCursorBridgeTokenEnvironmentVariable;
        private const string FixtureAssetDirectory = "Tests/PlayMode/Fixtures/ReplayPose";
        private readonly List<ReplayBatchContext> _batches = new();
        private ulong _sequence;
        private string _stagedMcap;
        private string _priorToken;
        private bool _ownsTokenOverride;

        internal GameObject Root { get; private set; }
        internal FoxgloveManager Manager { get; private set; }
        internal ReplayPoseReference Reference { get; private set; }
        internal ReplayPoseCursor Cursor { get; private set; }
        internal ReplayPoseFrameWriter Writer { get; private set; }
        internal ReplayPoseFrameObserver Observer { get; private set; }
        internal Uri RemoteMcapBaseUri { get; private set; }
        internal string RemoteMcapBearer { get; private set; }
        internal Transform[] Targets { get; private set; }
        internal int Generation { get; private set; } = 1;
        internal string VerifiedDigest { get; private set; }
        internal string StartupProblem { get; private set; }
        internal IReadOnlyList<ReplayBatchContext> Batches => _batches;

        internal IEnumerator StartReplayPoseScene(
            bool bindDecoy = false, bool addPhysics = false, bool serveRemoteMcap = false,
            string referenceDirectory = null, string stagingDirectory = null)
        {
            Assert.That(Object.FindObjectsByType<FoxgloveManager>(FindObjectsSortMode.None), Is.Empty,
                "The replay pose experiment needs an isolated PlayMode scene.");
            StageReference(referenceDirectory, stagingDirectory);

            Root = new GameObject("Replay pose experiment");
            Root.SetActive(false);
            Manager = Root.AddComponent<FoxgloveManager>();
            Writer = Root.AddComponent<ReplayPoseFrameWriter>();
            Observer = Root.AddComponent<ReplayPoseFrameObserver>();

            var referenceTargets = Reference.Row("gap").targets;
            var parent = MakeChild(referenceTargets[0].parent, Root.transform);
            parent.SetLocalPositionAndRotation(new Vector3(4f, 2f, -5f), Quaternion.Euler(15f, 35f, 0f));
            Targets = Array.ConvertAll(referenceTargets, target => MakeChild(target.child, parent));
            if (addPhysics)
                Targets[0].gameObject.AddComponent<Rigidbody>().useGravity = false;

            var mappings = new FoxgloveReplayObjectAdapter.FrameMapping[Targets.Length];
            for (var i = 0; i < Targets.Length; i++)
            {
                var mappedTarget = i == 0 && bindDecoy ? MakeChild("replay_pose_decoy", parent) : Targets[i];
                mappings[i] = new FoxgloveReplayObjectAdapter.FrameMapping
                {
                    ChildFrameId = referenceTargets[i].child,
                    Target = mappedTarget
                };
            }

            var adapter = Root.AddComponent<FoxgloveReplayObjectAdapter>();
            AssignSerialized(adapter, "_manager", Manager);
            AssignSerialized(adapter, "_autoLookup", false);
            AssignSerialized(adapter, "_driveScene", false);
            AssignSerialized(adapter, "_frameOverrides", mappings);

            var port = ReserveLoopbackPort();
            var cursorPort = ReserveLoopbackPort(port);
            var bearer = Guid.NewGuid().ToString("N");
            _priorToken = Environment.GetEnvironmentVariable(CursorTokenVariable);
            Environment.SetEnvironmentVariable(CursorTokenVariable, bearer);
            _ownsTokenOverride = true;
            Cursor = new ReplayPoseCursor(cursorPort, bearer);

            AssignSerialized(Manager, "_port", port);
            AssignSerialized(Manager, "_runInBackground", false);
            AssignSerialized(Manager, "_enableReplay", true);
            AssignSerialized(Manager, "_replayAutoPlay", false);
            AssignSerialized(Manager, "_enableRecording", false);
            AssignSerialized(Manager, "_enablePlaybackControl", false);
            AssignSerialized(Manager, "_enableRemoteMcapFileServer", serveRemoteMcap);
            if (serveRemoteMcap)
            {
                var remotePort = ReserveLoopbackPort(port, cursorPort);
                var token = Environment.GetEnvironmentVariable(FoxgloveManager.RemoteMcapFileServerTokenEnvironmentVariable);
                RemoteMcapBaseUri = new Uri($"http://127.0.0.1:{remotePort}/");
                RemoteMcapBearer = string.IsNullOrEmpty(token) ? bearer : token.Trim();
                AssignSerialized(Manager, "_remoteMcapFileServerPort", remotePort);
                AssignSerialized(Manager, "_remoteMcapFileServerToken", bearer);
            }
            AssignSerialized(Manager, "_enableReplayCursorBridge", true);
            AssignSerialized(Manager, "_replayCursorBridgePort", cursorPort);
            AssignSerialized(Manager, "_replayCursorBridgeToken", bearer);
            AssignSerialized(Manager, "_replayFilePath", _stagedMcap);
            AssignSerialized(Manager, "_inputCoordinateMode", CoordinateMode.RightHand);
            Root.SetActive(true);
            Manager.OnReplayBatchCompleted += RecordReplayBatch;

            var clock = Stopwatch.StartNew();
            do
            {
                yield return Cursor.ReadState(clock);
                if (Cursor.State != null && Cursor.State.PausedStateProblem(Reference) == null)
                {
                    yield return null;
                    yield return null;
                    yield return Cursor.ReadState(clock);
                    break;
                }
                yield return null;
            } while (clock.Elapsed.TotalSeconds < ReplayPoseCursor.BudgetSeconds);

            TestContext.WriteLine($"W0 idle GET {Cursor.Status}: {Cursor.Response}");
            StartupProblem = Cursor.State?.PausedStateProblem(Reference);
            if (Cursor.State == null)
                StartupProblem = "A scoped idle GET was not available.";
            else if (StartupProblem == null && (HasId(Cursor.State.sceneProgress.latestAccepted)
                                                    || HasId(Cursor.State.sceneProgress.lastDispatched)))
                StartupProblem = "The fixture already has a cursor receipt before its first seek.";
            if (StartupProblem != null)
                StartupProblem += $" Last GET {Cursor.Status}: {Cursor.Response}";
        }

        internal void BeginReplayPoseTrace() => _batches.Clear();

        internal ulong NextReplayPoseSequence() => ++_sequence;

        internal void ReloadStagedReplay()
        {
            Generation++;
            Manager.Runtime.DisableReplay();
            Manager.Runtime.EnableReplay(_stagedMcap);
        }

        internal IEnumerator StopReplayPoseScene()
        {
            CloseScene();
            yield return null;
            if (_stagedMcap != null && File.Exists(_stagedMcap))
                File.Delete(_stagedMcap);
        }

        private void CloseScene()
        {
            try
            {
                if (Manager != null)
                {
                    Manager.OnReplayBatchCompleted -= RecordReplayBatch;
                    Manager.StopServer();
                }
            }
            finally
            {
                Cursor?.CloseConnection();
                if (Root != null)
                    Object.Destroy(Root);
                if (_ownsTokenOverride)
                    Environment.SetEnvironmentVariable(CursorTokenVariable, _priorToken);
            }
        }

        private void StageReference(string referenceDirectory, string stagingDirectory)
        {
            var source = referenceDirectory ?? Path.Combine(Application.dataPath, FixtureAssetDirectory);
            Reference = JsonUtility.FromJson<ReplayPoseReference>(File.ReadAllText(Path.Combine(source, "seek.expected.json")));
            var directory = stagingDirectory ?? Path.GetFullPath(Path.Combine(Application.dataPath, "../../build/phase215"));
            Directory.CreateDirectory(directory);
            _stagedMcap = Path.Combine(directory, $"seek-{Guid.NewGuid():N}.mcap");
            File.Copy(Path.Combine(source, "seek.mcap.bytes"), _stagedMcap);
            using var input = File.OpenRead(_stagedMcap);
            using var sha = SHA256.Create();
            VerifiedDigest = BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
            Assert.That(VerifiedDigest, Is.EqualTo(Reference.sha256), "MCAP and golden pose table digest");
            TestContext.WriteLine($"Fixture SHA-256 {VerifiedDigest}, range {Reference.startNs}..{Reference.endNs}");
        }

        private static bool HasId(ReplayPoseCursorRecord record) => !string.IsNullOrEmpty(record?.id);

        private static Transform MakeChild(string name, Transform parent)
        {
            var child = new GameObject(name).transform;
            child.SetParent(parent, false);
            return child;
        }

        private static int ReserveLoopbackPort(int excludedPort = 0, int secondExcludedPort = 0)
        {
            int port;
            do
            {
                var listener = new TcpListener(IPAddress.Loopback, 0);
                try
                {
                    listener.Start();
                    port = ((IPEndPoint)listener.LocalEndpoint).Port;
                }
                finally
                {
                    listener.Stop();
                }
            } while (port == excludedPort || port == secondExcludedPort);
            return port;
        }

        private static void AssignSerialized(Component component, string name, object value)
        {
            var field = component.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingFieldException(component.GetType().Name, name);
            field.SetValue(component, value);
        }

        private void RecordReplayBatch(ReplayBatchContext batch) => _batches.Add(batch);
    }
}
