// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Purpose: Verify R2FU PR #59 node-creation lifecycle behavior for ROS2UnityCore and ROS2UnityComponent.

using System;
using System.Diagnostics;
using System.Reflection;
using NUnit.Framework;
using ROS2;

namespace Unity2Foxglove.Tests.EditMode.Ros2ForUnity
{
    /// <summary>Covers creation-time disposal rejection and post-registration shutdown release.</summary>
    [Category("R2fuExecutorRace")]
    public sealed class R2fuNodeCreationLifecycleTests
    {
        [Test]
        public void CoreRejectsNodeDisposedByCreationLogCallback()
        {
            using (var core = new ROS2UnityCore())
            {
                Assert.That(core.Ok(), Is.True, "R2FU core did not initialize.");
                VerifyRejectsNodeDisposedByCreationLogCallback(
                    name => core.CreateNode(name),
                    "u2f_core_creation_shutdown_" + Process.GetCurrentProcess().Id);
            }
        }

        [Test]
        public void ComponentRejectsNodeDisposedByCreationLogCallback()
        {
            WithComponent(component =>
            {
                Assert.That(component.Ok(), Is.True, "R2FU component did not initialize.");
                VerifyRejectsNodeDisposedByCreationLogCallback(
                    name => component.CreateNode(name),
                    "u2f_component_creation_shutdown_" + Process.GetCurrentProcess().Id);
            });
        }

        [Test]
        public void CoreReleasesNodeDisposedByShutdownAfterCreation()
        {
            using (var core = new ROS2UnityCore())
            {
                Assert.That(core.Ok(), Is.True, "R2FU core did not initialize.");
                VerifyReleasesNodeDisposedAfterRegistration(
                    core.CreateNode("u2f_core_post_creation_shutdown_" + Process.GetCurrentProcess().Id),
                    node => core.TryRemoveNode(node));
            }
        }

        [Test]
        public void ComponentReleasesNodeDisposedByShutdownAfterCreation()
        {
            WithComponent(component =>
            {
                Assert.That(component.Ok(), Is.True, "R2FU component did not initialize.");
                VerifyReleasesNodeDisposedAfterRegistration(
                    component.CreateNode("u2f_component_post_creation_shutdown_" + Process.GetCurrentProcess().Id),
                    node => component.TryRemoveNode(node));
            });
        }

        private static void VerifyRejectsNodeDisposedByCreationLogCallback(Func<string, ROS2Node> createNode, string nodeName)
        {
            LogLevel previousLevel = Ros2csLogger.LogLevel;
            bool shutdownCalled = false;
            try
            {
                Ros2csLogger.SetCallback(LogLevel.INFO, message =>
                {
                    if (!shutdownCalled && message is string text && text.Contains("Node initialized"))
                    {
                        shutdownCalled = true;
                        Ros2cs.Shutdown();
                    }
                });
                Ros2csLogger.LogLevel = LogLevel.INFO;

                Exception creationError = null;
                try
                {
                    createNode(nodeName);
                }
                catch (Exception error)
                {
                    creationError = error;
                }

                Assert.That(shutdownCalled, Is.True, "The creation log callback must shut down ros2cs.");
                Assert.That(Ros2cs.Ok(), Is.False, "The creation log callback must finish native shutdown.");
                Assert.That(creationError, Is.TypeOf<ObjectDisposedException>(),
                    "R2FU must reject a native node disposed before executor registration.");
            }
            finally
            {
                Ros2csLogger.SetCallback(LogLevel.INFO, UnityEngine.Debug.Log);
                Ros2csLogger.LogLevel = previousLevel;
            }
        }

        private static void VerifyReleasesNodeDisposedAfterRegistration(ROS2Node node, Func<ROS2Node, bool> tryRemoveNode)
        {
            INode native = ReadNativeNode(node);
            Assert.That(native, Is.Not.Null, "The registered node must expose its backing INode.");

            Ros2cs.Shutdown();

            Assert.That(native.IsDisposed, Is.True, "Shutdown must dispose the registered native node.");
            Assert.That(() => node.CreatePublisher<std_msgs.msg.String>("/u2f_r2fu_disposed_node_topic"),
                Throws.InvalidOperationException, "A registered node of a shut down context must reject entity creation.");
            Assert.That(tryRemoveNode(node), Is.True,
                "The owner must release a node that a shutdown disposed after registration.");
        }

        private static INode ReadNativeNode(ROS2Node node)
        {
            PropertyInfo property = typeof(ROS2Node).GetProperty("NativeNode", BindingFlags.Instance | BindingFlags.NonPublic);
            return property?.GetValue(node) as INode;
        }

        private static void WithComponent(Action<ROS2UnityComponent> body)
        {
            var host = new UnityEngine.GameObject("r2fu-node-creation-lifecycle-test");
            var component = host.AddComponent<ROS2UnityComponent>();
            try
            {
                body(component);
            }
            finally
            {
                try
                {
                    typeof(ROS2UnityComponent).GetMethod("OnDestroy", BindingFlags.NonPublic | BindingFlags.Instance)
                        ?.Invoke(component, null);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(host);
                }
            }
        }
    }
}
