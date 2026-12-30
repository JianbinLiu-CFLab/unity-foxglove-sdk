// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime/Unity.RerunSDK.Core.Tests
// Purpose: Reads files that are old, cut, damaged, joined or too large.

using Apache.Arrow;
using Apache.Arrow.Ipc;
using Apache.Arrow.Types;
using Google.Protobuf;
using Rerun.Common.V1Alpha1;
using Rerun.LogMsg.V1Alpha1;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Unity.RerunSDK.IO.Rrd;
using Xunit;
using static RrdSampleFiles;
using Schema = Apache.Arrow.Schema;

/// <summary>Tests of the two readers with files that are not complete recordings of this version.</summary>
public class RrdReaderLimitTests
{
    private static readonly RrdReadOptions StrictMode = new() { Strict = true };

    private static byte[] TwoScalars(bool withIndex = true, string recording = "rec") => RecordingOf((encoder, write) =>
    {
        write(encoder.EncodeScalarMessage(recording, "app", "a", 1, FrameTime(1)));
        write(encoder.EncodeScalarMessage(recording, "app", "b", 2, FrameTime(2)));
    }, withIndex: withIndex);

    private static RrdIndexedReader IndexedReaderOf(byte[] file, RrdReadOptions? options = null)
        => RrdIndexedReader.Open(new MemoryStream(file), options);

    /// <summary>A file with one message, whose content the test decides.</summary>
    private static byte[] FileWith(ulong kind, byte[] content, ulong? declaredSize = null)
        => RecordingOf((_, _) => { }, withIndex: false)
            .Concat(BitConverter.GetBytes(kind)).Concat(BitConverter.GetBytes(declaredSize ?? (ulong)content.Length)).Concat(content).ToArray();

    private static ArrowMsg ScalarContent(Action<ArrowMsg> change)
    {
        var message = ArrowMsg.Parser.ParseFrom(new ManagedRerunEncoder(RerunRecordingCompression.None)
            .EncodeScalarMessage("rec", "app", "a", 1, FrameTime(1)).RrdPayload);
        change(message);
        return message;
    }

    private static void AssertBothReject<TException>(byte[] file, string expectedText, RrdReadOptions? options = null)
        where TException : Exception
    {
        var streamed = Assert.Throws<TException>(() => StreamedChunks(file, options));
        Assert.Contains(expectedText, streamed.Message);
        var indexed = Assert.Throws<TException>(() => IndexedReaderOf(file, options));
        Assert.Contains(expectedText, indexed.Message);
    }

    [Theory]
    [InlineData("RRF0", 0, 23)]
    [InlineData("RRF1", 0, 23)]
    [InlineData("RRF2", 0, 22)]
    [InlineData("RRF2", 0, 0)]
    public void OldFilesAreRejected(string format, byte major, byte minor)
    {
        var file = TwoScalars();
        System.Text.Encoding.ASCII.GetBytes(format).CopyTo(file, 0);
        file[4] = major;
        file[5] = minor;
        AssertBothReject<NotSupportedException>(file, "0.23");
    }

    [Fact]
    public void OtherFilesAreRejected()
    {
        AssertBothReject<InvalidDataException>(new byte[40], "not a Rerun recording");
        AssertBothReject<InvalidDataException>(new byte[5], "not a Rerun recording");
        AssertBothReject<InvalidDataException>(System.Array.Empty<byte>(), "not a Rerun recording");
        var otherSerializer = TwoScalars();
        otherSerializer[9] = 1;
        AssertBothReject<NotSupportedException>(otherSerializer, "0.23");
    }

    [Fact]
    public void OtherColumnVersionsAreRejected()
    {
        var file = TwoScalars(withIndex: false);
        var place = file.AsSpan().IndexOf("0.1.3"u8);
        file[place + 4] = (byte)'2';
        AssertBothReject<NotSupportedException>(file, "rerun rrd migrate");
    }

    [Fact]
    public void FilesWithoutAnIndexAreScanned()
    {
        var file = TwoScalars(withIndex: false);
        using var reader = IndexedReaderOf(file, StrictMode);

        Assert.False(reader.HasIndex);
        Assert.False(reader.IsTruncated);
        Assert.Equal(new[] { "/a", "/b" }, reader.Chunks.Select(entry => entry.EntityPath));
        Assert.Equal(StreamedChunks(file).Select(TextOf), reader.Chunks.Select(entry => TextOf(reader.Read(entry))));
    }

    [Fact]
    public void WrongIndexChecksumFallsBack()
    {
        var file = TwoScalars();
        var expected = StreamedChunks(file).Select(TextOf);
        file[^13] ^= 1;
        using var reader = IndexedReaderOf(file);

        Assert.False(reader.HasIndex);
        Assert.Contains("checksum", Assert.Single(reader.Warnings));
        Assert.Equal(expected, reader.Chunks.Select(entry => TextOf(reader.Read(entry))));
    }

    [Fact]
    public void StrictModeRejectsAWrongIndex()
    {
        var file = TwoScalars();
        file[^13] ^= 1;
        Assert.Contains("checksum", Assert.Throws<InvalidDataException>(() => IndexedReaderOf(file, StrictMode)).Message);
    }

    [Fact]
    public void CutFilesKeepTheirCompleteChunks()
    {
        var file = TwoScalars();
        var complete = StreamedChunks(file).Select(TextOf).ToList();
        using var index = IndexedReaderOf(file);
        var ends = index.Chunks.Select(entry => entry.Offset + entry.Size).ToList();
        // Without the next message, a file that ends behind a message looks like a recording without an index.
        var messageEnds = ends.Append(RrdConstants.StreamHeaderSize).Append(index.Chunks[0].Offset - RrdConstants.MessageHeaderSize).ToList();
        for (var length = RrdConstants.StreamHeaderSize; length < file.Length; length++)
        {
            var cut = file.AsSpan(0, length).ToArray();
            var expected = complete.Take(ends.Count(end => end <= length));
            using var streaming = new RrdStreamingReader(new MemoryStream(cut));
            Assert.Equal(expected, RemainingChunks(streaming).Select(TextOf));
            using var indexed = IndexedReaderOf(cut);
            Assert.Equal(expected, indexed.Chunks.Select(entry => TextOf(indexed.Read(entry))));
            Assert.Equal(!messageEnds.Contains(length), streaming.IsTruncated);
            Assert.Equal(!messageEnds.Contains(length), indexed.IsTruncated);
        }
    }

    [Fact]
    public void CutMessagesAreReported()
    {
        var file = TwoScalars(withIndex: false);
        var cut = file.AsSpan(0, file.Length - 1).ToArray();
        using var streaming = new RrdStreamingReader(new MemoryStream(cut));
        Assert.Single(RemainingChunks(streaming));
        Assert.True(streaming.IsTruncated);

        AssertBothReject<InvalidDataException>(cut, "ends inside a message", StrictMode);
    }

    [Fact]
    public void ChangedBytesNeverCrash()
    {
        var random = new Random(239);
        foreach (var compression in new[] { RerunRecordingCompression.None, RerunRecordingCompression.Lz4 })
        {
            var original = EveryKind(compression);
            for (var attempt = 0; attempt < 300; attempt++)
            {
                var file = (byte[])original.Clone();
                for (var change = random.Next(1, 4); change > 0; change--) file[random.Next(file.Length)] = (byte)random.Next(256);
                foreach (var read in new Action[] { () => StreamedChunks(file).ForEach(chunk => TextOf(chunk)), () => ReadByIndex(file) })
                {
                    var error = Record.Exception(read);
                    Assert.True(error is null or InvalidDataException or RrdLimitException or NotSupportedException, $"attempt {attempt}: {error}");
                }
            }
        }
    }

    private static void ReadByIndex(byte[] file)
    {
        using var reader = IndexedReaderOf(file);
        foreach (var entry in reader.Chunks) TextOf(reader.Read(entry));
    }

    [Fact]
    public void SizesAreCheckedBeforeReading()
    {
        AssertBothReject<RrdLimitException>(FileWith(2, new byte[8], 1UL << 60), "larger than the limit");
        AssertBothReject<RrdLimitException>(FileWith(2, new byte[8], ulong.MaxValue), "larger than the limit");
        var large = ScalarContent(message =>
        {
            message.Compression = Compression.Lz4;
            message.UncompressedSize = 1UL << 40;
        });
        AssertBothReject<RrdLimitException>(FileWith(2, large.ToByteArray()), "larger than the limit");
    }

    [Fact]
    public void EveryLimitCanBeSet()
    {
        var file = TwoScalars();
        AssertBothReject<RrdLimitException>(TwoScalars(withIndex: false), "larger than the limit", new RrdReadOptions { MaximumMessageBytes = 100 });
        using var indexed = IndexedReaderOf(file, new RrdReadOptions { MaximumMessageBytes = 100 });
        Assert.Contains("larger than the limit", Assert.Throws<RrdLimitException>(() => indexed.Read(indexed.Chunks[0])).Message);
        AssertBothReject<RrdLimitException>(TwoScalars(withIndex: false), "larger than the limit", new RrdReadOptions { MaximumUncompressedBytes = 100 });
        AssertBothReject<RrdLimitException>(TwoScalars(withIndex: false), "more rows than the limit", new RrdReadOptions { MaximumRowsPerChunk = 0 });
        Assert.Contains("larger than the limit", Assert.Throws<RrdLimitException>(
            () => IndexedReaderOf(file, new RrdReadOptions { MaximumFooterBytes = 100 })).Message);
    }

    [Theory]
    [InlineData(4UL)]
    [InlineData(1UL << 40)]
    public void UnknownMessagesAreRejected(ulong kind)
        => AssertBothReject<InvalidDataException>(FileWith(kind, new byte[8]), "unknown message");

    [Fact]
    public void DamagedMessagesAreRejected()
    {
        AssertBothReject<InvalidDataException>(FileWith(2, new byte[] { 0xFF, 0xFF, 0xFF }), "damaged");
        AssertBothReject<InvalidDataException>(FileWith(2, ScalarContent(m => m.Payload = ByteString.CopyFrom(new byte[40])).ToByteArray()), "damaged");
        AssertBothReject<InvalidDataException>(FileWith(2, ScalarContent(m => m.StoreId = null).ToByteArray()), "damaged");
        AssertBothReject<InvalidDataException>(FileWith(2, ScalarContent(m =>
        {
            m.Compression = Compression.Lz4;
            m.UncompressedSize = 5;
        }).ToByteArray()), "damaged");
    }

    /// <summary>A file with one scalar row that has more columns.</summary>
    private static byte[] FileWithColumns(params (string Name, IArrowArray Values)[] additional)
    {
        var original = new ManagedRerunEncoder(RerunRecordingCompression.None, RerunPayloadTargets.Rrd, keepSmallRows: true)
            .EncodeScalarMessage("rec", "app", "a", 1.5, FrameTime(3)).Row!.Columns;
        var data = new Dictionary<string, string> { ["rerun:kind"] = "data" };
        var fields = original.Schema.FieldsList.Take(1)
            .Concat(additional.Select(column => new Field(column.Name, column.Values.Data.DataType, true, data)))
            .Concat(original.Schema.FieldsList.Skip(1)).ToList();
        var originalArrays = Enumerable.Range(0, original.ColumnCount).Select(original.Column).ToList();
        var schema = new Schema(fields, original.Schema.Metadata);
        using var bytes = new MemoryStream();
        using (var writer = new ArrowStreamWriter(bytes, schema, leaveOpen: true))
        {
            writer.WriteRecordBatch(new RecordBatch(schema,
                originalArrays.Take(1).Concat(additional.Select(column => column.Values)).Concat(originalArrays.Skip(1)), 1));
            writer.WriteEnd();
        }
        return FileWith(2, ScalarContent(message => message.Payload = ByteString.CopyFrom(bytes.ToArray())).ToByteArray());
    }

    [Fact]
    public void OnlyColumnsOfOtherTypesAreSkipped()
    {
        var days = new ListArray.Builder(Date32Type.Default);
        days.Append();
        ((Date32Array.Builder)days.ValueBuilder).Append(new DateTime(2026, 1, 3)).Append(new DateTime(2026, 1, 4));
        var names = new ListArray.Builder(StringType.Default);
        names.Append();
        ((StringArray.Builder)names.ValueBuilder).Append("left").Append("right");
        var file = FileWithColumns(
            ("Custom:day", new Date32Array.Builder().Append(new DateTime(2026, 1, 2)).Build()), ("Custom:days", days.Build()),
            ("Custom:nothing", new NullArray(1)),
            ("Custom:side", new DictionaryArray(new DictionaryType(Int32Type.Default, new ListType(StringType.Default), false),
                new Int32Array.Builder().Append(0).Build(), names.Build())));

        var chunk = Assert.Single(StreamedChunks(file));
        Assert.Equal(new[] { "Custom:day", "Custom:days", "Custom:nothing", "Custom:side" }, chunk.UnsupportedColumns);
        Assert.Equal("[[1.5]]", TextOf(Assert.Single(chunk.Columns).Values));
        Assert.Equal(3, Assert.Single(chunk.Timelines).Values[0]);
    }

    private static ArrowBuffer BufferOf<T>(params T[] values) where T : struct => new ArrowBuffer.Builder<T>().Append(values).Build();

    private static IArrowArray ArrayOf(IArrowType type, int length, int nullCount, ArrowBuffer[] buffers, params ArrayData[] children)
        => ArrowArrayFactory.BuildArray(new ArrayData(type, length, nullCount, 0, buffers, children));

    /// <summary>One row with a list of whole numbers.</summary>
    private static IArrowArray NumberList(int[] offsets, int count, int nullCount = 0)
        => ArrayOf(new ListType(Int32Type.Default), 1, 0, new[] { ArrowBuffer.Empty, BufferOf(offsets) },
            new ArrayData(Int32Type.Default, count, nullCount, 0, new[] { ArrowBuffer.Empty, BufferOf(7, 8) }));

    private static IArrowArray DeepList(int depth)
    {
        var data = new Int32Array.Builder().Append(1).Build().Data;
        for (var i = 0; i < depth; i++)
            data = new ArrayData(new ListType(data.DataType), 1, 0, 0, new[] { ArrowBuffer.Empty, BufferOf(0, 1) }, new[] { data });
        return ArrowArrayFactory.BuildArray(data);
    }

    [Fact]
    public void ListsAreReadWithTheirNesting()
    {
        Assert.Equal("[[7,8]]", TextOf(Assert.Single(StreamedChunks(FileWithColumns(("x", NumberList(new[] { 0, 2 }, 2))))).Columns[0].Values));
        Assert.Single(StreamedChunks(FileWithColumns(("x", DeepList(20)))));
    }

    public static TheoryData<string> WrongTables => new() { "first offset", "order of offsets", "last offset", "buffer size", "null flags", "null count", "binary width", "fixed lists", "row count", "depth" };

    [Theory]
    [MemberData(nameof(WrongTables))]
    public void TablesThatDoNotFitAreRejected(string mistake)
    {
        var column = mistake switch
        {
            "first offset" => NumberList(new[] { -1, 1 }, 2),
            "order of offsets" => NumberList(new[] { 2, 1 }, 2),
            "last offset" => NumberList(new[] { 0, 3 }, 2),
            "buffer size" => NumberList(new[] { 0, 100 }, 100),
            "null flags" => NumberList(new[] { 0, 2 }, 2, nullCount: 1),
            "null count" => ArrayOf(Int32Type.Default, 1, 1, new[] { BufferOf((byte)1), BufferOf(7) }),
            // Eight times this width has more than 32 bits, and the lower ones look like a single byte.
            "binary width" => ArrayOf(new FixedSizeBinaryType((1 << 29) + 1), 1, 0, new[] { ArrowBuffer.Empty, BufferOf(7, 8) }),
            "fixed lists" => ArrayOf(new FixedSizeListType(Int32Type.Default, 3), 1, 0, new[] { ArrowBuffer.Empty },
                new ArrayData(Int32Type.Default, 2, 0, 0, new[] { ArrowBuffer.Empty, BufferOf(7, 8) })),
            "row count" => new Int32Array.Builder().Append(1).Append(2).Build(),
            _ => DeepList(40)
        };
        AssertBothReject<InvalidDataException>(FileWithColumns(("x", column)), "damaged");
    }

    [Theory]
    [InlineData("rec", "other")]
    [InlineData("other", "rec")]
    public void FirstRecordingIsRead(string first, string second)
    {
        var file = RecordingOf((encoder, write) =>
        {
            write(encoder.EncodeScalarMessage(first, "app", "a", 1, FrameTime(1)));
            write(encoder.EncodeScalarMessage(second, "app", "b", 2, FrameTime(2)));
            write(encoder.EncodeScalarMessage(first, "app", "c", 3, FrameTime(3)));
        });
        using var streaming = new RrdStreamingReader(new MemoryStream(file));
        Assert.Equal(new[] { "/a", "/c" }, RemainingChunks(streaming).Select(chunk => chunk.EntityPath));
        Assert.Contains($"'{second}'", Assert.Single(streaming.Warnings));

        using var indexed = IndexedReaderOf(file);
        Assert.True(indexed.HasIndex);
        Assert.Equal(new[] { "/a", "/c" }, indexed.Chunks.Select(entry => entry.EntityPath));
        Assert.Contains($"'{second}'", Assert.Single(indexed.Warnings));
    }

    [Fact]
    public void BlueprintsAreSkipped()
    {
        var blueprint = ScalarContent(message => message.StoreId.Kind = StoreKind.Blueprint).ToByteArray();
        var file = FileWith(2, blueprint).Concat(TwoScalars(withIndex: false).Skip(RrdConstants.StreamHeaderSize)).ToArray();
        using var reader = new RrdStreamingReader(new MemoryStream(file));
        Assert.Equal(new[] { "/a", "/b" }, RemainingChunks(reader).Select(chunk => chunk.EntityPath));
        Assert.Empty(reader.Warnings);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void JoinedFilesAreReadToTheEnd(bool firstHasAnIndex)
    {
        var file = TwoScalars(firstHasAnIndex).Concat(TwoScalars()).ToArray();
        Assert.Equal(4, StreamedChunks(file).Count);
        using var reader = IndexedReaderOf(file);
        Assert.False(reader.HasIndex);
        Assert.Equal(new[] { "/a", "/b", "/a", "/b" }, reader.Chunks.Select(entry => TextOf(reader.Read(entry)).Split(' ')[2]));
    }

    [Fact]
    public void IndexMustNameTheChunkThatIsRead()
    {
        var file = TwoScalars();
        using var original = IndexedReaderOf(file);
        var (first, second) = (original.Chunks[0], original.Chunks[1]);
        Assert.Equal(first.Size, second.Size);
        System.Array.Copy(file, second.Offset, file, first.Offset, first.Size);

        using var reader = IndexedReaderOf(file);
        Assert.Contains("another chunk", Assert.Throws<InvalidDataException>(() => reader.Read(reader.Chunks[0])).Message);
        Assert.Equal("/b", reader.Read(reader.Chunks[1]).EntityPath);
    }

    [Fact]
    public void JoinedCopiesAreReadToTheEnd()
    {
        // The index of the second copy fits the first copy too, but it does not know the second one.
        var file = TwoScalars();
        using var reader = IndexedReaderOf(file.Concat(file).ToArray());
        Assert.False(reader.HasIndex);
        Assert.Equal(4, reader.Chunks.Count);
    }
}
