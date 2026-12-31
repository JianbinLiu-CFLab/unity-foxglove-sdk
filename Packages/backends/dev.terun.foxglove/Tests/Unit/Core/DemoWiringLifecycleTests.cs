// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Schemas.PointCloud;
using Unity.FoxgloveSDK.Utilities;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    [Trait("Domain", "Core")]
    public sealed class DemoWiringLifecycleTests
    {
        [Fact]
        public void RunInBackgroundLeaseDoesNotClobberAnotherOwner()
        {
            var value = false;
            var lease = RunInBackgroundLease.Acquire(() => value, next => value = next);
            Assert.True(value);

            value = false;
            Assert.False(lease.Release());
            Assert.False(value);
        }

        [Fact]
        public void RunInBackgroundLeaseKeepsGlobalSettingForOverlappingOwners()
        {
            var value = false;
            var first = RunInBackgroundLease.Acquire(() => value, next => value = next);
            var second = RunInBackgroundLease.Acquire(() => value, next => value = next);

            Assert.True(first.Release());
            Assert.True(value);
            Assert.True(second.Release());
            Assert.False(value);
        }

        [Fact]
        public void WiringGenerationRejectsQueuedCallbacksAfterReenable()
        {
            var gate = new WiringGenerationGate();
            var first = gate.Activate();
            gate.Invalidate();
            var second = gate.Activate();

            Assert.NotEqual(first, second);
            Assert.False(gate.IsCurrent(first));
            Assert.True(gate.IsCurrent(second));
        }

        [Fact]
        public void DemoWiringOwnershipRunsEveryCleanupAfterAFailure()
        {
            var order = new List<string>();
            var ownership = new DemoWiringOwnership();
            ownership.Add(() =>
            {
                order.Add("first");
                throw new InvalidOperationException("first cleanup failure");
            });
            ownership.Add(() => order.Add("second"));
            ownership.Add(() =>
            {
                order.Add("third");
                throw new InvalidOperationException("third cleanup failure");
            });

            var error = Assert.Throws<InvalidOperationException>(() => ownership.Dispose());

            Assert.Equal("third cleanup failure", error.Message);
            Assert.Equal(new[] { "third", "second", "first" }, order);
            ownership.Dispose();
            Assert.Equal(new[] { "third", "second", "first" }, order);
        }

        [Fact]
        public void OptionalStartExecutorGateReportsMissingHookOnceAndPreservesTruthfulState()
        {
            var gate = new OptionalStartExecutorGate();
            var warnings = 0;
            var starts = 0;

            Assert.False(gate.TryStart(null, () => warnings++));
            Assert.False(gate.TryStart(() => starts++, () => warnings++));
            Assert.True(gate.Attempted);
            Assert.False(gate.Started);
            Assert.Equal(1, warnings);
            Assert.Equal(0, starts);

            gate.Reset();
            Assert.True(gate.TryStart(() => starts++, () => warnings++));
            Assert.True(gate.TryStart(() => starts++, () => warnings++));
            Assert.True(gate.Started);
            Assert.Equal(1, starts);
            Assert.Equal(1, warnings);
        }

        [Fact]
        public void MazeCoordinateAuthorityAppliesNonDefaultModeToBothDirections()
        {
            var fields = new Dictionary<string, CoordinateMode>();
            CoordinateModeAuthority.Apply((name, value) => fields[name] = value, CoordinateMode.LeftHand);

            Assert.Equal(CoordinateMode.LeftHand, fields[CoordinateModeAuthority.OutputFieldName]);
            Assert.Equal(CoordinateMode.LeftHand, fields[CoordinateModeAuthority.InputFieldName]);
        }

        [Fact]
        public void DynamicTfAnchorPreservesNonIdentityPose()
        {
            var pose = PackedPointCloudTfAnchorResolver.Resolve(
                positionX: 1f,
                positionY: 2f,
                positionZ: 3f,
                rotationX: 0f,
                rotationY: 0f,
                rotationZ: 0.70710677f,
                rotationW: 0.70710677f,
                offsetX: 0.5f,
                offsetY: -0.25f,
                offsetZ: 1f,
                offsetRotationX: 0.2f,
                offsetRotationY: -0.3f,
                offsetRotationZ: 0.4f,
                offsetRotationW: 0.8f);

            Assert.Equal(3.5f, pose.TranslationX, 4);
            Assert.Equal(-1.25f, pose.TranslationY, 4);
            Assert.Equal(3f, pose.TranslationZ, 4);
            Assert.Equal(-0.42426406f, pose.RotationX, 4);
            Assert.Equal(0.07071068f, pose.RotationY, 4);
            Assert.Equal(0.49497474f, pose.RotationZ, 4);
            Assert.Equal(0.70710677f, pose.RotationW, 4);
        }

        [Fact]
        public void DemoWiringOwnershipSupportsDisableAndReenableWithoutStaleResources()
        {
            var store = new FoxgloveParameterStore();
            var activeCallbacks = new HashSet<string>(StringComparer.Ordinal);

            DemoWiringOwnership Enable(string generation)
            {
                var ownership = new DemoWiringOwnership();
                ownership.Add(store.RegisterOwned("/" + generation + "/color", new JValue(1), "number", true));
                ownership.Add(store.RegisterOwned("/" + generation + "/scale", new JValue(1), "number", true));
                activeCallbacks.Add(generation + ":parameter");
                ownership.Add(() => activeCallbacks.Remove(generation + ":parameter"));
                activeCallbacks.Add(generation + ":client");
                ownership.Add(() => activeCallbacks.Remove(generation + ":client"));
                return ownership;
            }

            var first = Enable("first");
            Assert.Equal(2, store.GetAllWireParameters().Count);
            Assert.Equal(2, activeCallbacks.Count);

            first.Dispose();
            Assert.Empty(store.GetAllWireParameters());
            Assert.Empty(activeCallbacks);

            var second = Enable("second");
            Assert.Equal(new[] { "/second/color", "/second/scale" }, store.GetAllWireParameters().Select(x => x.Name).OrderBy(x => x));
            Assert.Equal(new[] { "second:client", "second:parameter" }, activeCallbacks.OrderBy(x => x));

            second.Dispose();
            second.Dispose();
            Assert.Empty(store.GetAllWireParameters());
            Assert.Empty(activeCallbacks);
        }

        [Fact]
        public void DemoWiringBootstrapRollsBackPartiallyAcquiredResourcesBeforeRetry()
        {

            var store = new FoxgloveParameterStore();
            var activeCallbacks = new HashSet<string>(StringComparer.Ordinal);
            var committed = false;
            var ownership = new DemoWiringOwnership();

            try
            {
                ownership.Add(store.RegisterOwned("/cube/color", new JValue(1), "number", true));
                ownership.Add(store.RegisterOwned("/cube/scale", new JValue(1), "number", true));
                activeCallbacks.Add("parameter");
                ownership.Add(() => activeCallbacks.Remove("parameter"));
                throw new InvalidOperationException("injected initial-state failure");
            }
            catch (InvalidOperationException)
            {
            }
            finally
            {
                if (!committed)
                    ownership.Dispose();
            }

            Assert.Empty(store.GetAllWireParameters());
            Assert.Empty(activeCallbacks);

            var retry = new DemoWiringOwnership();
            retry.Add(store.RegisterOwned("/cube/color", new JValue(2), "number", true));
            activeCallbacks.Add("retry");
            retry.Add(() => activeCallbacks.Remove("retry"));
            Assert.Single(store.GetAllWireParameters());
            Assert.Equal(new[] { "retry" }, activeCallbacks);
            retry.Dispose();
            Assert.Empty(store.GetAllWireParameters());
            Assert.Empty(activeCallbacks);
        }
    }
}
