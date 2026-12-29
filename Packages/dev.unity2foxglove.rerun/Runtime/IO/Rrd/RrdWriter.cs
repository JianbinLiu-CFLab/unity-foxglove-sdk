// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Rrd
// Purpose: Writes Rerun RRD stream records, manifests, and footer metadata.

// Low-level RRD binary stream writer.
// Handles the custom RRD framing protocol: StreamHeader, MessageHeader,
// End message, and StreamFooter.

using System;
using System.IO;
using Google.Protobuf;
using Rerun.LogMsg.V1Alpha1;
using Unity.RerunSDK.Util;

namespace Unity.RerunSDK.IO.Rrd
{
    /// <summary>
    /// Provides RRD Constants support for Unity2Rerun.
    /// </summary>
    public static class RrdConstants
    {
        public static readonly byte[] FourCC = { (byte)'R', (byte)'R', (byte)'F', (byte)'2' };
        /// <summary>
        /// RRD message kind for End records.
        /// </summary>
        public const ulong MsgKindEnd = 0;
        /// <summary>
        /// RRD message kind for SetStoreInfo records.
        /// </summary>
        public const ulong MsgKindSetStoreInfo = 1;
        /// <summary>
        /// RRD message kind for ArrowMsg chunk records.
        /// </summary>
        public const ulong MsgKindArrowMsg = 2;
        /// <summary>
        /// Byte size of the fixed RRD stream header.
        /// </summary>
        public const int StreamHeaderSize = 12;
        /// <summary>
        /// Byte size of one fixed RRD message header.
        /// </summary>
        public const int MessageHeaderSize = 16;
        /// <summary>
        /// Byte size of the fixed RRD stream footer.
        /// </summary>
        public const int StreamFooterFixedSize = 32;
        /// <summary>
        /// Byte size of the non-entry RRD stream footer section.
        /// </summary>
        public const int StreamFooterStaticPartSize = 12;
        /// <summary>
        /// CRC seed used by Rerun stream footer validation.
        /// </summary>
        public const uint StreamFooterCrcSeed = 7850921;
    }

    /// RRD binary stream writer that produces .rrd files.
    public class RrdWriter : IDisposable
    {
        private readonly Stream _stream;
        private long _numWritten;
        private bool _finished;

        public RrdWriter(Stream stream)
        {
            _stream = stream;
        }

        /// Write the StreamHeader: "RRF2" + version + encoding options.
        public void WriteStreamHeader()
        {
            var buf = new byte[RrdConstants.StreamHeaderSize];
            buf[0] = (byte)'R'; buf[1] = (byte)'R'; buf[2] = (byte)'F'; buf[3] = (byte)'2';
            // CrateVersion 0.23.0: [major, minor, patch, meta]
            buf[4] = 0; buf[5] = 23; buf[6] = 0; buf[7] = 0;
            // EncodingOptions: compression=0 (Off), serializer=2 (Protobuf)
            buf[8] = 0; buf[9] = 2; buf[10] = 0; buf[11] = 0;

            _stream.Write(buf, 0, buf.Length);
            _numWritten += buf.Length;
        }

        /// Write a message: MessageHeader + payload.
        public RrdPayloadSpan WriteMessage(ulong kind, byte[] payload)
        {
            if (_finished)
                throw new InvalidOperationException("Cannot write to an RRD stream after it has been finalized.");

            var span = WriteMessageHeader(kind, payload.Length);
            _stream.Write(payload, 0, payload.Length);
            return span;
        }

        private RrdPayloadSpan WriteMessageHeader(ulong kind, int payloadLength)
        {
            var header = new byte[RrdConstants.MessageHeaderSize];
            BitConverter.GetBytes(kind).CopyTo(header, 0);
            BitConverter.GetBytes((ulong)payloadLength).CopyTo(header, 8);

            var payloadOffset = _numWritten + header.Length;
            _stream.Write(header, 0, header.Length);
            _numWritten += header.Length + payloadLength;

            return new RrdPayloadSpan((ulong)payloadOffset, (ulong)payloadLength);
        }
        /// <summary>
        /// Flushes buffered output without changing ownership or finalization state.
        /// </summary>
        public void Flush()
        {
            _stream.Flush();
        }

        /// Mark the stream as finished without appending an End message or StreamFooter.
        public void FinishNoFooter()
        {
            _finished = true;
        }
        /// <summary>
        /// Handles the FinishWithFooter workflow for this component.
        /// </summary>
        public void FinishWithFooter(RrdFooter footer)
        {
            if (_finished)
                return;

            // The index of a long recording is large, so it goes to the file without another copy in memory.
            var footerSpan = WriteMessageHeader(RrdConstants.MsgKindEnd, footer.CalculateSize());
            var checksum = new ChecksumStream(_stream, RrdConstants.StreamFooterCrcSeed);
            footer.WriteTo(checksum);
            WriteStreamFooter(footerSpan, checksum.Checksum);
            _finished = true;
            _stream.Flush();
        }

        private void WriteStreamFooter(RrdPayloadSpan footerSpan, uint crc)
        {
            var entry = new byte[20];
            BitConverter.GetBytes(footerSpan.Offset).CopyTo(entry, 0);
            BitConverter.GetBytes(footerSpan.Length).CopyTo(entry, 8);
            BitConverter.GetBytes(crc).CopyTo(entry, 16);

            var fixedPart = new byte[RrdConstants.StreamFooterStaticPartSize];
            RrdConstants.FourCC.CopyTo(fixedPart, 0);
            fixedPart[4] = (byte)'F';
            fixedPart[5] = (byte)'O';
            fixedPart[6] = (byte)'O';
            fixedPart[7] = (byte)'T';
            BitConverter.GetBytes(1u).CopyTo(fixedPart, 8);

            _stream.Write(entry, 0, entry.Length);
            _stream.Write(fixedPart, 0, fixedPart.Length);
            _numWritten += entry.Length + fixedPart.Length;
        }
        /// <summary>
        /// Stops the component or service and releases owned runtime resources.
        /// </summary>
        public void Dispose()
        {
            if (!_finished) FinishNoFooter();
            _stream?.Dispose();
        }

        /// <summary>Passes everything on to another stream and computes its checksum.</summary>
        private sealed class ChecksumStream : Stream
        {
            private readonly Stream _target;
            private readonly XxHash32.Running _hash;

            internal ChecksumStream(Stream target, uint seed)
            {
                _target = target;
                _hash = new XxHash32.Running(seed);
            }

            internal uint Checksum => _hash.Result;

            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

            public override void Write(byte[] buffer, int offset, int count)
            {
                _hash.Append(buffer, offset, count);
                _target.Write(buffer, offset, count);
            }

            public override void Flush() => _target.Flush();
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
        }
    }
}
