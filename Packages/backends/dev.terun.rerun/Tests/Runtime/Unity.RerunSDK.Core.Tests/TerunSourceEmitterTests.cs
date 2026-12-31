// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime/Unity.RerunSDK.Core.Tests
// Purpose: Checks the rules that the source generator and the Player build share.

using System;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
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
        => Assert.Equal(kind, TerunSourceEmitter.KindOf(type.FullName!));

    /// The Player build knows the names without the @ of the script.
    [Fact]
    public void NamesFromReflectionCanBeKeywords()
    {
        var entries = new[] { TerunSourceEmitter.MemberKind.Field, TerunSourceEmitter.MemberKind.Property }.Select(kind =>
            new TerunSourceEmitter.LogEntry(TerunSourceEmitter.LogKind.Scalar, kind, "event", "System.Int32", "a", 1, null!)).ToArray();

        var generated = CSharpSyntaxTree.ParseText(TerunSourceEmitter.EmitClass("new.object", "class", entries));

        Assert.Empty(generated.GetDiagnostics());
        var root = generated.GetRoot();
        Assert.Equal("class", root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single().Identifier.ValueText);
        Assert.Equal(2, root.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
            .Count(access => access.Expression is ThisExpressionSyntax && access.Name.Identifier.ValueText == "event"));
    }

    [Fact]
    public void EveryClassHasItsOwnFile()
    {
        var names = new[] { "Robot", "ROBOT", "Game.Robot", "Game_Robot", "Größe", "GRÖßE" }.Select(TerunSourceEmitter.FileNameOf).ToList();

        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(names[0], TerunSourceEmitter.FileNameOf("Robot"));
        Assert.All(names, name => Assert.DoesNotContain(name, character => System.IO.Path.GetInvalidFileNameChars().Contains(character)));
    }

    [Theory]
    [InlineData(TerunSourceEmitter.LogKind.TextLog, "WARN", "WARN")]
    [InlineData(TerunSourceEmitter.LogKind.TextLog, null, "INFO")]
    [InlineData(TerunSourceEmitter.LogKind.Scalar, "WARN", "INFO")]
    [InlineData(TerunSourceEmitter.LogKind.Transform3D, "WARN", "INFO")]
    public void OnlyTextLogsHaveALevel(TerunSourceEmitter.LogKind kind, string level, string expected)
        => Assert.Equal(expected, new TerunSourceEmitter.LogEntry(
            kind, TerunSourceEmitter.MemberKind.Field, "_value", "", "a", 1, level).Level);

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
