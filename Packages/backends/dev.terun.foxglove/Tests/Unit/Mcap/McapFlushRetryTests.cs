// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: MCAP writer/recorder flush retry, close idempotency, and remote manifest null-schema tolerance tests.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    [Trait("Domain", "Mcap")]
    public sealed class McapFlushRetryTests
    {
        [Fact]
                public void RemoteManifestMapperToleratesNullSchemasBeforeSorting()
                {
                    var initialization = new McapDataLoaderInitialization();
                    initialization.Schemas.Add(new McapDataLoaderSchema
                    {
                        SchemaId = 2,
                        Name = "Second",
                        Encoding = "jsonschema",
                        Data = new byte[] { 2 }
                    });
                    initialization.Schemas.Add(null);
                    initialization.Schemas.Add(new McapDataLoaderSchema
                    {
                        SchemaId = 1,
                        Name = "First",
                        Encoding = "jsonschema",
                        Data = new byte[] { 1 }
                    });

                    var manifest = RemoteMcapManifestMapper.FromInitialization(initialization, "review", "source", "/mcap");
                    var schemas = manifest.Sources.Single().Schemas;

                    Assert.Equal(new[] { 1, 2 }, schemas.Select(schema => (int)schema.Id).ToArray());
                }

        [Fact]
                public void McapRecorderDisposeAfterCloseDoesNotAppendBytes()
                {
                    using var stream = new MemoryStream();
                    var recorder = new McapRecorder(stream, leaveOpen: true);
                    recorder.AddChannel(1, "/review/mcap", "json", "Review.Schema", "jsonschema", "{}");
                    recorder.WriteMessage(1, 10UL, new byte[] { 1, 2, 3 });

                    recorder.Close();
                    var closedLength = stream.Length;
                    recorder.Dispose();

                    Assert.Equal(closedLength, stream.Length);
                    AssertMcapMagic(stream);
                }

        [Fact]
                public void McapWriterRetriesFlushAfterTransientFailure()
                {
                    var stream = new TransientFlushStream();
                    var writer = new McapWriter(stream, leaveOpen: true);

                    writer.Dispose();
                    writer.Dispose();

                    Assert.Equal(2, stream.FlushAttempts);
                    Assert.False(stream.Disposed);
                }

        [Fact]
                public void McapRecorderRetriesWriterFlushAfterClose()
                {
                    var stream = new TransientFlushStream(throwOnFlushAttempt: 2);
                    var recorder = new McapRecorder(stream, leaveOpen: false);

                    recorder.Close();
                    recorder.Dispose();
                    recorder.Dispose();

                    Assert.Equal(3, stream.FlushAttempts);
                    Assert.True(stream.Disposed);
                }

        private static void AssertMcapMagic(MemoryStream stream)
                {
                    var bytes = stream.ToArray();
                    Assert.True(bytes.Length >= 16);
                    Assert.Equal(new byte[] { 0x89, (byte)'M', (byte)'C', (byte)'A', (byte)'P', 0x30, 0x0D, 0x0A },
                        bytes.Take(8).ToArray());
                    Assert.Equal(new byte[] { 0x89, (byte)'M', (byte)'C', (byte)'A', (byte)'P', 0x30, 0x0D, 0x0A },
                        bytes.Skip(bytes.Length - 8).Take(8).ToArray());
                }

        private sealed class TransientFlushStream : MemoryStream
                {
                    private readonly int _throwOnFlushAttempt;

                    public TransientFlushStream(int throwOnFlushAttempt = 1)
                    {
                        _throwOnFlushAttempt = throwOnFlushAttempt;
                    }

                    public int FlushAttempts { get; private set; }
                    public bool Disposed { get; private set; }

                    public override void Flush()
                    {
                        FlushAttempts++;
                        if (FlushAttempts == _throwOnFlushAttempt)
                            throw new IOException("transient flush failure");
                        base.Flush();
                    }

                    protected override void Dispose(bool disposing)
                    {
                        Disposed = true;
                        base.Dispose(disposing);
                    }
                }
    }
}
