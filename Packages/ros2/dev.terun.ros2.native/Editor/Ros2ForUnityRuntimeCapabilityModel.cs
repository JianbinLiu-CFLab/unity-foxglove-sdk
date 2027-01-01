// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Editor
// Purpose: Parse immutable runtime RMW and communication capabilities from runtime manifests.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Newtonsoft.Json.Linq;

namespace Unity2Foxglove.Ros2ForUnity.Editor
{
    internal sealed class Ros2ForUnityRuntimeCommunicationMode
    {
        public Ros2ForUnityRuntimeCommunicationMode(
            string id,
            string displayName,
            string rmwImplementation,
            bool isDefault)
        {
            Id = id ?? string.Empty;
            DisplayName = displayName ?? string.Empty;
            RmwImplementation = rmwImplementation ?? string.Empty;
            IsDefault = isDefault;
        }

        public string Id { get; }
        public string DisplayName { get; }
        public string RmwImplementation { get; }
        public bool IsDefault { get; }
    }

    internal sealed class Ros2ForUnityRuntimeCapabilities
    {
        public Ros2ForUnityRuntimeCapabilities(
            IReadOnlyList<Ros2ForUnityRuntimeCommunicationMode> communicationModes,
            string defaultRmwImplementation)
            : this(
                string.Empty,
                string.Empty,
                string.Empty,
                communicationModes,
                defaultRmwImplementation,
                isValid: true,
                diagnostic: string.Empty)
        {
        }

        public Ros2ForUnityRuntimeCapabilities(
            string runtimeId,
            string rosDistro,
            string platform,
            IReadOnlyList<Ros2ForUnityRuntimeCommunicationMode> communicationModes,
            string defaultRmwImplementation,
            bool isValid,
            string diagnostic)
        {
            var copy = communicationModes == null
                ? Array.Empty<Ros2ForUnityRuntimeCommunicationMode>()
                : Copy(communicationModes);
            CommunicationModes = new ReadOnlyCollection<Ros2ForUnityRuntimeCommunicationMode>(copy);
            RuntimeId = runtimeId ?? string.Empty;
            RosDistro = rosDistro ?? string.Empty;
            Platform = platform ?? string.Empty;
            DefaultRmwImplementation = defaultRmwImplementation ?? string.Empty;
            IsValid = isValid;
            Diagnostic = diagnostic ?? string.Empty;
            DefaultCommunicationMode = FindDefault(copy);
            SupportsZenoh = ContainsRmw(copy, Ros2ForUnityRuntimeCapabilityParser.ZenohRmwImplementation);
        }

        public IReadOnlyList<Ros2ForUnityRuntimeCommunicationMode> CommunicationModes { get; }
        public string RuntimeId { get; }
        public string RosDistro { get; }
        public string Platform { get; }
        public Ros2ForUnityRuntimeCommunicationMode DefaultCommunicationMode { get; }
        public string DefaultRmwImplementation { get; }
        public bool IsValid { get; }
        public string Diagnostic { get; }
        public bool SupportsZenoh { get; }

        public Ros2ForUnityRuntimeCommunicationMode FindMode(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
                return null;

            for (var i = 0; i < CommunicationModes.Count; i++)
            {
                var mode = CommunicationModes[i];
                if (string.Equals(mode.Id, id, StringComparison.Ordinal))
                    return mode;
            }

            return null;
        }

        private static Ros2ForUnityRuntimeCommunicationMode[] Copy(
            IReadOnlyList<Ros2ForUnityRuntimeCommunicationMode> source)
        {
            var copy = new Ros2ForUnityRuntimeCommunicationMode[source.Count];
            for (var i = 0; i < source.Count; i++)
                copy[i] = source[i];
            return copy;
        }

        private static Ros2ForUnityRuntimeCommunicationMode FindDefault(
            IReadOnlyList<Ros2ForUnityRuntimeCommunicationMode> modes)
        {
            for (var i = 0; i < modes.Count; i++)
            {
                if (modes[i].IsDefault)
                    return modes[i];
            }

            return modes.Count > 0 ? modes[0] : null;
        }

        private static bool ContainsRmw(
            IReadOnlyList<Ros2ForUnityRuntimeCommunicationMode> modes,
            string rmwImplementation)
        {
            for (var i = 0; i < modes.Count; i++)
            {
                if (string.Equals(modes[i].RmwImplementation, rmwImplementation, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }
    }
}
