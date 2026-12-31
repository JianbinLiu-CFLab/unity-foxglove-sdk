// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core/Runtime
// Purpose: FoxgloveRuntime RuntimeAndSchema responsibilities.

using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using static Unity.FoxgloveSDK.Transport.TransportStatsSnapshot;

namespace Unity.FoxgloveSDK.Core
{
    public partial class FoxgloveRuntime
    {
        /// <summary>
        /// Public schema access is a guarded view rather than the raw injected
        /// registry.  Callers may retain the view across a failed Stop, but a
        /// registration cannot mutate the next-session definition set until the
        /// retired session has finished cleanup.
        /// </summary>
        private sealed class GuardedSchemaRegistry : IEncodingAwareSchemaRegistry, ISchemaRegistrySnapshot
        {
            private readonly ISchemaRegistry _inner;
            private readonly Func<bool> _mutationAllowed;

            internal GuardedSchemaRegistry(ISchemaRegistry inner, Func<bool> mutationAllowed)
            {
                _inner = inner ?? throw new ArgumentNullException(nameof(inner));
                _mutationAllowed = mutationAllowed;
            }

            public bool TryGetSchema(string name, out SchemaEntry entry)
                => _inner.TryGetSchema(name, out entry);

            public bool TryGetSchema(string name, string encoding, out SchemaEntry entry)
            {
                if (_inner is IEncodingAwareSchemaRegistry encodingAware)
                    return encodingAware.TryGetSchema(name, encoding, out entry);

                if (!_inner.TryGetSchema(name, out entry))
                    return false;

                return string.Equals(entry.Encoding, encoding, StringComparison.OrdinalIgnoreCase);
            }

            public void Register(SchemaEntry entry)
            {
                if (_mutationAllowed != null && !_mutationAllowed())
                    throw new InvalidOperationException(
                        "Schema registry mutations are unavailable while session cleanup is pending.");
                _inner.Register(entry);
            }

            public IReadOnlyList<SchemaEntry> GetSchemaSnapshot()
                => _inner is ISchemaRegistrySnapshot snapshot
                    ? snapshot.GetSchemaSnapshot()
                    : Array.Empty<SchemaEntry>();
        }
    }
}
