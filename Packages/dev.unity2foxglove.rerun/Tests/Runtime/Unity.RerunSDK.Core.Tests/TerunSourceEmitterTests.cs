// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime/Unity.RerunSDK.Core.Tests
// Purpose: Checks the rules that the source generator and the Player build share.

using System;
using Unity.RerunSDK.Editor;
using Xunit;

public class TerunSourceEmitterTests
{
    [Theory]
    [InlineData(typeof(string), TerunSourceEmitter.LogKind.TextLog)]
    [InlineData(typeof(byte), TerunSourceEmitter.LogKind.Scalar)]
    [InlineData(typeof(sbyte), TerunSourceEmitter.LogKind.Scalar)]
    [InlineData(typeof(short), TerunSourceEmitter.LogKind.Scalar)]
    [InlineData(typeof(ushort), TerunSourceEmitter.LogKind.Scalar)]
    [InlineData(typeof(int), TerunSourceEmitter.LogKind.Scalar)]
    [InlineData(typeof(uint), TerunSourceEmitter.LogKind.Scalar)]
    [InlineData(typeof(long), TerunSourceEmitter.LogKind.Scalar)]
    [InlineData(typeof(ulong), TerunSourceEmitter.LogKind.Scalar)]
    [InlineData(typeof(float), TerunSourceEmitter.LogKind.Scalar)]
    [InlineData(typeof(double), TerunSourceEmitter.LogKind.Scalar)]
    [InlineData(typeof(bool), null)]
    [InlineData(typeof(char), null)]
    [InlineData(typeof(decimal), null)]
    [InlineData(typeof(string[]), null)]
    [InlineData(typeof(DayOfWeek), null)]
    public void TypeDecidesTheKind(Type type, TerunSourceEmitter.LogKind? kind)
        => Assert.Equal(kind, TerunSourceEmitter.KindOf(type.FullName));

    [Theory]
    [InlineData("logs//bad")]
    [InlineData(" ")]
    [InlineData(null)]
    public void InvalidPathsAreRejected(string path)
    {
        var entry = new TerunSourceEmitter.LogEntry(
            TerunSourceEmitter.LogKind.TextLog, TerunSourceEmitter.MemberKind.Field, "_status", "System.String", path, 1, "INFO");

        Assert.Throws<ArgumentException>(() => TerunSourceEmitter.EmitClass("", "BadLog", new[] { entry }));
    }
}
