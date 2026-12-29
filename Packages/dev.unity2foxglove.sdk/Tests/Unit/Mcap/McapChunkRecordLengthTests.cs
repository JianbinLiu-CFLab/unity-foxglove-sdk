// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: Reject chunk inner record lengths that do not fit in int instead of truncating them.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    /// <summary>Rejects chunk inner record lengths that do not fit in int and protects MCAP magic bytes.</summary>
    public sealed class McapChunkRecordLengthTests
    {
        [Fact]
        /// <summary>A length whose low 32 bits fit the buffer must still be rejected.</summary>
        public void OversizedInnerRecordLengthIsRejectedInsteadOfTruncated()
        {
            var records = new byte[10];
            records[0] = 0x07;
            BitConverter.TryWriteBytes(new Span<byte>(records, 1, 8), 0x1_0000_0001UL);
            if (!BitConverter.IsLittleEndian)
                Array.Reverse(records, 1, 8);

            var exception = Assert.Throws<InvalidDataException>(
                () => McapChunkReader.ReadMessages(records));
            Assert.Contains("exceeds int.MaxValue", exception.Message, StringComparison.Ordinal);
        }

        /// <summary>Replay Tick rejects oversized inner message and schema record lengths instead of truncating them.</summary>
        [Theory]
        [InlineData(McapWriter.OpcodeMessage)]
        [InlineData(McapWriter.OpcodeSchema)]
        public void OversizedInnerChunkRecordLengthThrowsDuringReplayTick(byte opcode)
        {
            using var engine = new McapReplayEngine();
            SetPrivateField(engine, "_summary", new McapFileSummary
            {
                Statistics = new McapStatistics { MessageStartTime = 0, MessageEndTime = 10 },
                ChunkIndexes = new List<McapChunkIndex>
                {
                    new McapChunkIndex { MessageStartTime = 0, MessageEndTime = 10 }
                }
            });
            SetPrivateField(engine, "_currentChunkIdx", 0);
            SetPrivateField(engine, "_currentUncompressed", BuildChunkRecordHeader(opcode, (ulong)int.MaxValue + 1UL));
            SetPrivateField(engine, "_readOffset", 0);
            SetPrivateProperty(engine, "IsLoaded", true);
            SetPrivateProperty(engine, "CanSeek", true);
            SetPrivateProperty(engine, "EndTimeNs", 10UL);
            SetPrivateProperty(engine, "CurrentStatus", McapReplayEngine.Status.Playing);

            Assert.Throws<InvalidDataException>(() => engine.Tick(10));
        }

        /// <summary>Mutating the array returned by McapWriter.Magic cannot corrupt subsequent written headers or magic matching.</summary>
        [Fact]
        public void McapWriterMagicMutationCannotCorruptWrittenHeader()
        {
            var externalMagic = McapWriter.Magic;
            externalMagic[0] = 0x00;

            using var ms = new MemoryStream();
            using (var writer = new McapWriter(ms, leaveOpen: true))
                writer.WriteMagic();

            var bytes = ms.ToArray();
            Assert.True(bytes.Length >= McapWriter.MagicLength);
            Assert.Equal((byte)0x89, bytes[0]);
            Assert.True(McapBinaryReader.MatchesMagic(bytes, 0));
        }

        private static byte[] BuildChunkRecordHeader(byte opcode, ulong length)
        {
            var bytes = new byte[9];
            bytes[0] = opcode;
            for (var i = 0; i < 8; i++)
                bytes[1 + i] = (byte)((length >> (8 * i)) & 0xFF);
            return bytes;
        }

        private static void SetPrivateField(object target, string name, object value)
        {
            var field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(field);
            field.SetValue(target, value);
        }

        private static void SetPrivateProperty(object target, string name, object value)
        {
            var property = target.GetType().GetProperty(
                name,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.NotNull(property);
            property.SetValue(target, value);
        }
    }
}
