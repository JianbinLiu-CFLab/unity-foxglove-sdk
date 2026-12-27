// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime/Unity.RerunSDK.Core.Tests
// Purpose: Compiles scripts with [Terun], runs the generated code and checks what the manager receives.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Unity.RerunSDK.SourceGenerators;
using Xunit;

public class TerunSourceGeneratorTests
{
    private const string Player = @"
namespace Game
{
    using Terun;
    using UnityEngine;

    public class BasePlayer : MonoBehaviour {}

    [Terun(""world/player"", Hz = 30f)]
    public partial class Player : BasePlayer
    {
        [Terun(""/logs/status"", Hz = 1f, Level = ""WARN"")] private string _status = ""ready"";
        [Terun(""metrics/speed"")] public float Speed { get; set; } = 1.5f;
        [Terun(""metrics/count"")] internal ulong _count = 7;
        [Terun(""world/target"")] private Transform _target = new Transform { name = ""target"" };
        [Terun(""world/wheel"")] private GameObject _wheel = new GameObject { transform = new Transform { name = ""wheel"" } };
        [Terun(""world/lost"")] private Transform _lost;

        private void OnEnable() {}
        private void OnDisable() {}
        private void OnDestroy() {}
    }
}";

    [Fact]
    public void MemberTypeDecidesWhatIsRecorded()
    {
        var recorded = PublishEverything(Player, "Game.Player");

        Assert.Equal(
            new[]
            {
                "metrics/count = 7", "metrics/speed = 1.5", "text /logs/status = ready WARN",
                "transform world/player = own", "transform world/target = target", "transform world/wheel = wheel",
            },
            recorded.OrderBy(row => row, StringComparer.Ordinal));
    }

    [Fact]
    public void EntriesCarryPathKindAndFrequency()
    {
        var entries = EntriesOf(Player, "Game.Player");

        Assert.Equal(
            new[]
            {
                "/logs/status TextLog 1 WARN", "metrics/count Scalar -1 INFO", "metrics/speed Scalar -1 INFO",
                "world/lost Transform3D -1 INFO", "world/player Transform3D 30 INFO", "world/target Transform3D -1 INFO",
                "world/wheel Transform3D -1 INFO",
            },
            entries.OrderBy(entry => entry, StringComparer.Ordinal));
    }

    [Fact]
    public void DerivedClassRecordsOnlyItsOwnValues()
    {
        var recorded = PublishEverything(@"
using Terun;
public partial class Vehicle : UnityEngine.MonoBehaviour { [Terun(""wheels"")] public int Wheels = 4; }
public partial class Truck : Vehicle { [Terun(""load"")] public int Load = 9; }", "Truck");

        Assert.Equal(new[] { "load = 9" }, recorded);
    }

    [Theory]
    [InlineData("TERUN001", "public class Bad : UnityEngine.MonoBehaviour { [Terun(\"a\")] string _a; }")]
    [InlineData("TERUN004", "public partial class Bad : UnityEngine.MonoBehaviour { [Terun(\"a\")] string _a, _b; }")]
    [InlineData("TERUN006", "public partial class Bad : UnityEngine.MonoBehaviour { [Terun(\"a\")] bool _a; }")]
    [InlineData("TERUN006", "public partial class Bad : UnityEngine.MonoBehaviour { [Terun(\"a\")] System.DayOfWeek _a; }")]
    [InlineData("TERUN006", "public partial class Bad : UnityEngine.MonoBehaviour { [field: Terun(\"a\")] bool A { get; } }")]
    [InlineData("TERUN007", "public partial class Bad<T> : UnityEngine.MonoBehaviour { [Terun(\"a\")] string _a; }")]
    [InlineData("TERUN007", "public partial class Outer { public partial class Bad : UnityEngine.MonoBehaviour { [Terun(\"a\")] string _a; } }")]
    [InlineData("TERUN007", "public partial class Outer<T> { [Terun(\"a\")] public partial class Bad : UnityEngine.MonoBehaviour {} }")]
    [InlineData("TERUN008", "public partial class Bad : UnityEngine.MonoBehaviour { [Terun(\"a//b\")] string _a; }")]
    [InlineData("TERUN008", "public partial class Bad : UnityEngine.MonoBehaviour { [Terun(\"\")] string _a; }")]
    [InlineData("TERUN009", "public partial class Bad : UnityEngine.MonoBehaviour { [Terun(\"a\", Hz = float.NaN)] string _a; }")]
    [InlineData("TERUN009", "public partial class Bad : UnityEngine.MonoBehaviour { [Terun(\"a\", Hz = 1f / 0f)] string _a; }")]
    [InlineData("TERUN014", "public partial class Bad : UnityEngine.MonoBehaviour { [Terun(\"a\")] static string _a; }")]
    [InlineData("TERUN014", "public partial class Bad : UnityEngine.MonoBehaviour { [Terun(\"a\")] const string A = \"\"; }")]
    [InlineData("TERUN014", "public partial class Bad : UnityEngine.MonoBehaviour { [Terun(\"a\")] static string A => \"\"; }")]
    [InlineData("TERUN014", "public partial class Bad : UnityEngine.MonoBehaviour { [field: Terun(\"a\")] static string A { get; } }")]
    [InlineData("TERUN014", "public partial class Bad : UnityEngine.MonoBehaviour { [field: Terun(\"a\")] event System.Action A; }")]
    [InlineData("TERUN014", "public partial class Bad : UnityEngine.MonoBehaviour { [Terun(\"a\")] string A { set {} } }")]
    [InlineData("TERUN014", "public partial class Bad : UnityEngine.MonoBehaviour { [Terun(\"a\")] string this[int i] => \"\"; }")]
    [InlineData("TERUN014", "interface IA { int A { get; } } public partial class Bad : UnityEngine.MonoBehaviour, IA { [Terun(\"a\")] int IA.A => 1; }")]
    [InlineData("TERUN023", "public partial class Bad { [Terun(\"a\")] string _a; }")]
    [InlineData("TERUN023", "public partial class Outer : UnityEngine.MonoBehaviour { struct Bad { [Terun(\"a\")] string _a; } }")]
    [InlineData("TERUN023", "[Terun(\"a\")] public partial class Bad {}")]
    public void WrongUseIsAnError(string id, string script)
    {
        var (diagnostics, _) = Generate("using Terun;\n" + script);

        var error = Assert.Single(diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.Equal(id, error.Id);
        Assert.NotEqual(Location.None, error.Location);
    }

    [Fact]
    public void EveryCharacterOfAnOptionIsKept()
    {
        var entries = EntriesOf(@"
public partial class Signs : UnityEngine.MonoBehaviour
{
    [Terun.Terun(""a"", Level = ""\""\\\r\n\t\0\u0085\u2028\u2029"")] public string Value;
}", "Signs");

        Assert.Equal(new[] { "a TextLog -1 \"\\\r\n\t\0\u0085\u2028\u2029" }, entries);
    }

    [Fact]
    public void ClassesWithSimilarNamesAreBothRecorded()
    {
        const string script = @"
namespace A { public partial class B_C : UnityEngine.MonoBehaviour { [Terun.Terun(""first"")] public int Value = 1; } }
namespace A_B { public partial class C : UnityEngine.MonoBehaviour { [Terun.Terun(""second"")] public int Value = 2; } }";

        Assert.Equal(new[] { "first = 1" }, PublishEverything(script, "A.B_C"));
        Assert.Equal(new[] { "second = 2" }, PublishEverything(script, "A_B.C"));
    }

    [Fact]
    public void ClassesThatDifferOnlyInCaseAreBothRecorded()
    {
        const string script = @"
public partial class Robot : UnityEngine.MonoBehaviour { [Terun.Terun(""first"")] public int Value = 1; }
public partial class ROBOT : UnityEngine.MonoBehaviour { [Terun.Terun(""second"")] public int Value = 2; }";

        Assert.Equal(new[] { "first = 1" }, PublishEverything(script, "Robot"));
        Assert.Equal(new[] { "second = 2" }, PublishEverything(script, "ROBOT"));
    }

    [Fact]
    public void AttributeCanHaveAnotherNameInTheScript()
    {
        var recorded = PublishEverything(@"
using Record = Terun.TerunAttribute;
[Record(""pose"")] public partial class Renamed : UnityEngine.MonoBehaviour
{
    [Record(""field"")] public int Value = 1;
    [Record(""property"")] public int Other => 2;
}", "Renamed");

        Assert.Equal(new[] { "field = 1", "property = 2", "transform pose = own" }, recorded.OrderBy(row => row, StringComparer.Ordinal));
    }

    [Fact]
    public void AttributeOnTheFieldOfAPropertyRecordsTheProperty()
    {
        var recorded = PublishEverything(@"
using Terun;
public partial class Hidden : UnityEngine.MonoBehaviour
{
    [field: Terun(""speed"")] public float Speed { get; private set; } = 3;
    [field: System.NonSerialized, Terun(""status"")] public string Status { get; } = ""ready"";
    [Terun(""first"")] [field: Terun(""second"")] public int Both { get; set; } = 4;
}", "Hidden");

        Assert.Equal(new[] { "first = 4", "second = 4", "speed = 3", "text status = ready INFO" },
            recorded.OrderBy(row => row, StringComparer.Ordinal));
    }

    [Fact]
    public void KeywordsCanBeNames()
    {
        var recorded = PublishEverything(@"
namespace @event.@new
{
    public partial class @class : UnityEngine.MonoBehaviour
    {
        [Terun.Terun(""field"")] public int @int = 1;
        [Terun.Terun(""property"")] public string @string => ""text"";
        [Terun.Terun(""object"")] public UnityEngine.GameObject @object = new UnityEngine.GameObject();
        [Terun.Terun(""pose"")] public UnityEngine.Transform @this = new UnityEngine.Transform();
    }
}", "event.new.class");

        Assert.Equal(new[] { "field = 1", "text property = text INFO", "transform object = own", "transform pose = own" },
            recorded.OrderBy(row => row, StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("Terun", "Terun.")]
    [InlineData("Unity.RerunSDK.Unity", "Terun.")]
    [InlineData("Game.Terun", "global::Terun.")]
    public void ScriptCanBeInANamespaceWithASimilarName(string ns, string qualifier)
    {
        var entries = EntriesOf(
            $"namespace {ns} {{ public partial class Robot : UnityEngine.MonoBehaviour {{ [{qualifier}Terun(\"a\")] public int Value; }} }}",
            ns + ".Robot");

        Assert.Single(entries);
    }

    [Fact]
    public void OtherAttributesAreIgnored()
    {
        var (diagnostics, compilation) = Generate(@"
public sealed class TerunLikeAttribute : System.Attribute {}
[TerunLike] public class Other { [TerunLike] bool _a, _b; }");

        Assert.Empty(diagnostics);
        Assert.Equal(2, compilation.SyntaxTrees.Count());
    }

    [Fact]
    public void OtherAttributesOnTheSameValueAreIgnored()
    {
        var entries = EntriesOf(@"
public sealed class MyTerunAttribute : System.Attribute {}
public partial class Both : UnityEngine.MonoBehaviour { [MyTerun, Terun.Terun(""a"")] public int Value; }", "Both");

        Assert.Single(entries);
    }

    private static List<string> PublishEverything(string script, string typeName)
    {
        var (source, manager) = Load(script, typeName);
        var type = source.GetType();
        for (var i = 0; i < (int)type.GetProperty("Terun_EntryCount")!.GetValue(source)!; i++)
            type.GetMethod("Terun_Publish")!.Invoke(source, new[] { i, manager });
        return (List<string>)manager.GetType().GetField("Rows")!.GetValue(manager)!;
    }

    private static List<string> EntriesOf(string script, string typeName)
    {
        var (source, _) = Load(script, typeName);
        var type = source.GetType();
        return Enumerable.Range(0, (int)type.GetProperty("Terun_EntryCount")!.GetValue(source)!)
            .Select(i => type.GetMethod("Terun_GetEntry")!.Invoke(source, new object[] { i })!.ToString()!).ToList();
    }

    private static (object Source, object Manager) Load(string script, string typeName)
    {
        var (diagnostics, compilation) = Generate(script);
        Assert.Empty(diagnostics);
        using var file = new MemoryStream();
        var result = compilation.Emit(file);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        var assembly = Assembly.Load(file.ToArray());
        return (Activator.CreateInstance(assembly.GetType(typeName, true)!)!,
            Activator.CreateInstance(assembly.GetType("Unity.RerunSDK.Unity.RerunManager", true)!)!);
    }

    private static (IReadOnlyList<Diagnostic> Diagnostics, Compilation Compilation) Generate(string script)
    {
        var compilation = CSharpCompilation.Create(
            "TerunScripts" + Guid.NewGuid().ToString("N"),
            new[] { CSharpSyntaxTree.ParseText(script), CSharpSyntaxTree.ParseText(UnityStubs) },
            new[]
            {
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
                MetadataReference.CreateFromFile(Path.Combine(
                    Path.GetDirectoryName(typeof(object).Assembly.Location)!, "System.Runtime.dll")),
                MetadataReference.CreateFromFile(typeof(List<>).Assembly.Location),
            },
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        CSharpGeneratorDriver.Create(new TerunSourceGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        return (diagnostics, output);
    }

    private const string UnityStubs = @"
namespace UnityEngine
{
    public class Transform { public string name = ""own""; }
    public class GameObject { public Transform transform = new Transform(); }
    public class MonoBehaviour { public Transform transform = new Transform(); }
    namespace Scripting { public sealed class PreserveAttribute : System.Attribute {} }
}

namespace Terun
{
    [System.AttributeUsage(System.AttributeTargets.Class | System.AttributeTargets.Field | System.AttributeTargets.Property)]
    public sealed class TerunAttribute : System.Attribute
    {
        public TerunAttribute(string entityPath) {}
        public float Hz { get; set; }
        public string Level { get; set; }
    }
}

namespace Unity.RerunSDK.Unity
{
    using System.Globalization;

    public enum TerunKind { TextLog, Scalar, Transform3D }

    public readonly struct TerunEntry
    {
        private readonly string _text;
        public TerunEntry(string entityPath, TerunKind kind, float hz, string level = ""INFO"")
            => _text = entityPath + "" "" + kind + "" "" + hz.ToString(CultureInfo.InvariantCulture) + "" "" + level;
        public override string ToString() => _text;
    }

    public interface ITerunSource
    {
        int Terun_EntryCount { get; }
        TerunEntry Terun_GetEntry(int index);
        void Terun_Publish(int index, RerunManager manager);
    }

    public class RerunManager
    {
        public System.Collections.Generic.List<string> Rows = new System.Collections.Generic.List<string>();
        public void LogText(string path, string text, string level) => Rows.Add(""text "" + path + "" = "" + text + "" "" + level);
        public void LogScalar(string path, double value) => Rows.Add(path + "" = "" + value.ToString(CultureInfo.InvariantCulture));
        public void LogTransform(string path, UnityEngine.Transform transform) => Rows.Add(""transform "" + path + "" = "" + transform.name);
    }
}
";
}
