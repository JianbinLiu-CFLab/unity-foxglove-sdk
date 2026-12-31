// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: Provider-neutral runtime scheduler for generated Terun sources.

using System;
using System.Collections.Generic;
using Unity.FoxgloveSDK.Util;
using UnityEngine;

namespace Unity.FoxgloveSDK.Components
{
    public sealed partial class FoxgloveLogHub : MonoBehaviour
    {
        public static void RegisterSource(
            IFoxgloveLogSource source)
        {
            if (source == null)
                return;
            var instance = _instance;
            if (instance != null)
            {
                instance.QueueAdd(source);
                return;
            }

            lock (PendingGate)
            {
                if (PendingSet.Add(source))
                    Pending.Add(source);
            }
        }

        public static void UnregisterSource(
            IFoxgloveLogSource source)
        {
            if (source == null)
                return;
            lock (PendingGate)
            {
                if (PendingSet.Remove(source))
                    Pending.Remove(source);
            }

            _instance?.QueueRemove(source);
        }

        public static bool Trigger(
            IFoxgloveLogSource source,
            int topicIndex)
        {
            if (source == null)
                return false;
            var instance = EnsureInstance();
            if (instance._iterating)
            {
                instance.QueueAdd(source);
                instance._deferredTriggers.Add(
                    new DeferredTrigger(source, topicIndex));
                return false;
            }

            instance.ApplyDeferred();
            if (!instance._sources.ContainsKey(source))
                instance.AddSourceNow(source);
            return instance.TryPublish(
                source,
                topicIndex,
                explicitTrigger: true);
        }

        public static bool TryGetTopicBus(
            out TerunTopicBus bus)
        {
            var instance = EnsureInstance();
            bus = instance != null ? instance.TopicBus : null;
            return bus != null;
        }

        public static bool TryGetTopicSinkRouter(
            out TerunTopicSinkRouter router)
        {
            var instance = EnsureInstance();
            router = instance != null ? instance.TopicSinkRouter : null;
            return router != null;
        }

    }
}
