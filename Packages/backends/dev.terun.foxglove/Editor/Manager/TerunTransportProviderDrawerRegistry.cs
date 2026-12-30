// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Manager
// Purpose: Editor-only extension registry for Provider controls inside the Manager Inspector.

using System;
using System.Collections.Generic;
using Unity.FoxgloveSDK.Components;
using UnityEditor;

namespace Unity.FoxgloveSDK.Editor
{
    public interface ITerunTransportProviderDrawer
    {
        string TransportId { get; }
        string DisplayName { get; }
        int Order { get; }
        TerunTransportCapabilities Capabilities { get; }

        void EnsureProvider(FoxgloveManager manager);
        void Draw(FoxgloveManager manager, SerializedObject managerObject);
    }

    public interface ITerunManagerSetupDrawer
    {
        string DrawerId { get; }
        int Order { get; }

        void Draw(
            FoxgloveManager manager,
            SerializedObject managerObject);
    }

    /// <summary>
    /// Domain-reload-scoped definitions only. Runtime Provider/component
    /// instances are never stored here.
    /// </summary>
    [InitializeOnLoad]
    public static class TerunTransportProviderDrawerRegistry
    {
        private static readonly TerunEditorDefinitionRegistry<
            ITerunTransportProviderDrawer> Drawers =
                new TerunEditorDefinitionRegistry<
                    ITerunTransportProviderDrawer>(
                    drawer => new TerunTransportId(
                            drawer.TransportId)
                        .Value,
                    drawer => drawer.Order);

        static TerunTransportProviderDrawerRegistry()
        {
        }

        public static void Register(ITerunTransportProviderDrawer drawer)
        {
            if (drawer == null)
                throw new ArgumentNullException(nameof(drawer));
            var id = new TerunTransportId(drawer.TransportId);
            if (id == FoxgloveWebSocketTransport.TransportId)
            {
                throw new InvalidOperationException(
                    "The built-in Foxglove WebSocket Provider ID is reserved.");
            }
            if (string.IsNullOrWhiteSpace(drawer.DisplayName))
                throw new ArgumentException("Provider drawer display name cannot be empty.", nameof(drawer));
            if (drawer.Capabilities == 0)
                throw new ArgumentException("Provider drawer capabilities cannot be empty.", nameof(drawer));

            if (Drawers.Register(drawer)
                == TerunEditorDefinitionRegistrationResult.Conflict)
            {
                throw new InvalidOperationException(
                    "Duplicate Terun Provider drawer ID '"
                    + id.Value
                    + "'. The ID is conflicted until domain reload.");
            }
        }

        public static IReadOnlyList<ITerunTransportProviderDrawer> Capture()
            => Drawers.Capture();

        public static bool IsConflicted(string transportId)
            => Drawers.IsConflicted(transportId);
    }

    /// <summary>
    /// Optional package setup controls that must remain available before a
    /// transport runtime or Provider component can exist.
    /// </summary>
    [InitializeOnLoad]
    public static class TerunManagerSetupDrawerRegistry
    {
        private static readonly TerunEditorDefinitionRegistry<
            ITerunManagerSetupDrawer> Drawers =
                new TerunEditorDefinitionRegistry<
                    ITerunManagerSetupDrawer>(
                    drawer => drawer.DrawerId,
                    drawer => drawer.Order);

        static TerunManagerSetupDrawerRegistry()
        {
        }

        public static void Register(
            ITerunManagerSetupDrawer drawer)
        {
            if (drawer == null)
                throw new ArgumentNullException(nameof(drawer));
            if (string.IsNullOrWhiteSpace(drawer.DrawerId))
            {
                throw new ArgumentException(
                    "Manager setup drawer ID cannot be empty.",
                    nameof(drawer));
            }

            if (Drawers.Register(drawer)
                == TerunEditorDefinitionRegistrationResult.Conflict)
            {
                throw new InvalidOperationException(
                    "Duplicate Manager setup drawer ID '"
                    + drawer.DrawerId
                    + "'. The ID is conflicted until domain reload.");
            }
        }

        public static IReadOnlyList<
            ITerunManagerSetupDrawer> Capture()
            => Drawers.Capture();
    }
}
