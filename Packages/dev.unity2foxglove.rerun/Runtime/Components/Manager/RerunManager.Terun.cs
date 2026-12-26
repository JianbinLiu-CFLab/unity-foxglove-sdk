// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Manager
// Purpose: Finds the scripts with [Terun] and records their values at the chosen frequency.

using System;
using UnityEngine;

namespace Unity.RerunSDK.Unity
{
    public partial class RerunManager
    {
        /// <summary>
        /// Updates the list of scripts with [Terun].
        /// </summary>
        public static void RegisterTerunSource(ITerunSource source)
        {
            if (source == null) return;
            if (!TerunSources.Contains(source))
                TerunSources.Add(source);
        }
        /// <summary>
        /// Updates the list of scripts with [Terun].
        /// </summary>
        public static void UnregisterTerunSource(ITerunSource source)
        {
            if (source == null) return;
            TerunSources.Remove(source);
        }

        private void DiscoverTerunSourcesIfDue()
        {
            if (!IsRecording)
                return;

            _terunDiscoveryTimer -= Time.deltaTime;
            if (_terunDiscoveryTimer > 0f)
                return;

            _terunDiscoveryTimer = TerunDiscoveryIntervalSeconds;
            DiscoverTerunSources();
        }

        private static void DiscoverTerunSources()
        {
#if UNITY_2023_1_OR_NEWER
            var behaviours = FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
#else
            var behaviours = FindObjectsOfType<MonoBehaviour>();
#endif
            foreach (var behaviour in behaviours)
            {
                if (behaviour is ITerunSource source)
                    RegisterTerunSource(source);
            }
        }

        /// <summary>A value without its own rate has a negative one and follows this Manager.</summary>
        internal float TerunRateOf(float hz) => hz < 0f ? _defaultPublishRateHz : hz;

        private void DriveTerunSources()
        {
            if (!IsRecording || TerunSources.Count == 0)
                return;

            _terunSnapshot.Clear();
            _terunSnapshot.AddRange(TerunSources);
            _terunStale.Clear();

            var dt = Time.deltaTime;
            foreach (var source in _terunSnapshot)
            {
                if (source == null)
                    continue;

                if (source is MonoBehaviour mb)
                {
                    if (mb == null)
                    {
                        _terunStale.Add(source);
                        continue;
                    }

                    if (!mb.isActiveAndEnabled)
                        continue;
                }

                int count;
                try
                {
                    count = source.Terun_EntryCount;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[Terun] Failed to read generated entry count: {ex.Message}");
                    continue;
                }

                if (count <= 0)
                    continue;

                if (!_terunTimers.TryGetValue(source, out var timers) || timers.Length != count)
                {
                    timers = new float[count];
                    _terunTimers[source] = timers;
                }

                for (var i = 0; i < count; i++)
                {
                    timers[i] -= dt;
                    if (timers[i] > 0f)
                        continue;

                    TerunEntry entry;
                    try
                    {
                        entry = source.Terun_GetEntry(i);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning($"[Terun] Failed to read generated entry {i}: {ex.Message}");
                        timers[i] = 1f;
                        continue;
                    }

                    var rate = TerunRateOf(entry.Hz);
                    timers[i] = rate > 0f ? 1f / rate : 0f;

                    try
                    {
                        source.Terun_Publish(i, this);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning($"[Terun] Generated publish failed for {entry.EntityPath}: {ex.Message}");
                    }
                }
            }

            foreach (var stale in _terunStale)
            {
                TerunSources.Remove(stale);
                _terunTimers.Remove(stale);
            }
        }
    }
}
