// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/FoxRun/OldRecordings
// Purpose: Lets recordings with the names of version 1.9 and older match the current schemas.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Unity.FoxgloveSDK.Schemas;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>Compares recordings with the names of version 1.9 and older with the current schemas.</summary>
    internal static class OldRecordingSchemas
    {
        private const string OldPackage = TerunOldNames.ProtobufPackage;
        private const string NewPackage = "terun";
        private const string Protobuf = "protobuf";

        /// <summary>Returns the current name of a schema from a recording.</summary>
        internal static string CurrentSchemaName(string name, string encoding)
            => string.Equals(encoding, Protobuf, StringComparison.Ordinal) ? Rename(name, OldPackage + ".", NewPackage + ".") : name;

        /// <summary>
        /// Returns the schemas with their old names when a recording uses the old names, and otherwise the schemas themselves.
        /// The hash of the recorded schemas covers the names, also inside the Protobuf descriptors.
        /// </summary>
        internal static ISchemaRegistry SchemasFor(ISchemaRegistry schemas, bool hasOldMetadata)
            => hasOldMetadata && schemas is ISchemaRegistrySnapshot snapshot ? new OldSchemas(schemas, snapshot) : schemas;

        private static string Rename(string text, string prefix, string replacement)
            => text != null && text.StartsWith(prefix, StringComparison.Ordinal) ? replacement + text.Substring(prefix.Length) : text;

        private static SchemaEntry WithOldNames(SchemaEntry entry)
        {
            var name = Rename(entry.Name, NewPackage + ".", OldPackage + ".");
            if (entry.Encoding != Protobuf || name == entry.Name || entry.RawContent == null
                || !TryRewrite(entry.RawContent, Part.Set, out var content))
                return entry;
            return new SchemaEntry { Name = name, Encoding = entry.Encoding, Content = Convert.ToBase64String(content), RawContent = content };
        }

        /// <summary>The parts of a FileDescriptorSet on the way to its names.</summary>
        private enum Part { Set, File, Message, Field }

        /// <summary>Copies one part of a FileDescriptorSet and writes its names as version 1.9 did.</summary>
        private static bool TryRewrite(byte[] data, Part part, out byte[] result)
        {
            result = null;
            var output = new List<byte>(data.Length + 64);
            for (var position = 0; position < data.Length;)
            {
                var start = position;
                if (!FoxRunInboundProtobuf.TryReadVarint(data, ref position, out var tag))
                    return false;
                switch (tag & 7)
                {
                    case 0 when FoxRunInboundProtobuf.TryReadVarint(data, ref position, out _):
                        output.AddRange(data.Skip(start).Take(position - start));
                        break;
                    case 2 when FoxRunInboundProtobuf.TryReadVarint(data, ref position, out var length) && length <= (ulong)(data.Length - position):
                        var content = data.Skip(position).Take((int)length).ToArray();
                        position += (int)length;
                        if (!TryRewriteField(part, tag >> 3, ref content))
                            return false;
                        FoxRunProtobufWire.WriteVarint(output, tag);
                        FoxRunProtobufWire.WriteVarint(output, (ulong)content.Length);
                        output.AddRange(content);
                        break;
                    default:
                        return false;
                }
            }
            result = output.ToArray();
            return true;
        }

        private static bool TryRewriteField(Part part, ulong number, ref byte[] content)
        {
            switch (part)
            {
                case Part.Set when number == 1: return TryRewrite(content, Part.File, out content);
                case Part.File when number == 4: return TryRewrite(content, Part.Message, out content);
                case Part.Message when number == 2: return TryRewrite(content, Part.Field, out content);
                case Part.File when number == 1: content = RenameText(content, NewPackage + "/", TerunOldNames.ProtobufFolder + "/"); return true;
                case Part.File when number == 2: content = RenameText(content, NewPackage, OldPackage); return true;
                case Part.Field when number == 6: content = RenameText(content, "." + NewPackage + ".", "." + OldPackage + "."); return true;
                default: return true;
            }
        }

        private static byte[] RenameText(byte[] text, string prefix, string replacement)
            => Encoding.UTF8.GetBytes(Rename(Encoding.UTF8.GetString(text), prefix, replacement));

        private sealed class OldSchemas : ISchemaRegistry, ISchemaRegistrySnapshot
        {
            private readonly ISchemaRegistry _schemas;
            private readonly ISchemaRegistrySnapshot _snapshot;

            internal OldSchemas(ISchemaRegistry schemas, ISchemaRegistrySnapshot snapshot)
            {
                _schemas = schemas;
                _snapshot = snapshot;
            }

            public bool TryGetSchema(string name, out SchemaEntry entry) => _schemas.TryGetSchema(name, out entry);
            public void Register(SchemaEntry entry) => throw new NotSupportedException();
            public IReadOnlyList<SchemaEntry> GetSchemaSnapshot() => _snapshot.GetSchemaSnapshot()?.Select(WithOldNames).ToList();
        }
    }
}
