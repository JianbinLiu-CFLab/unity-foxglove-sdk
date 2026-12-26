// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Behavior coverage for the source-text delegate-target manifest analyzer.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Unity2Foxglove.SourceTextDelegateTargets;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class DelegateTargetManifestAnalyzerTests
    {
        private static readonly string Root = Path.Combine(Path.GetTempPath(), "terundt-root") + Path.DirectorySeparatorChar;
        private const string FixturePath = "Packages/fixture/Tests/Unit/Fixture.cs";

        private const string Prelude =
            "using System;\nusing System.Collections.Generic;\nusing System.Threading.Tasks;\n" +
            "namespace Fixture\n{\n    public delegate void ValidationDelegate();\n    public unsafe delegate void PointerDelegate(int* value);\n" +
            "    public interface IProbe { void Probe(); }\n" +
            "    public static class Holder { public static void Used() { } public static void Noop() { } }\n" +
            "    public static class Outer { public static class Inner { public static void Deep() { } } }\n" +
            "    public sealed class Probe : IProbe { void IProbe.Probe() { } }\n" +
            "    public static class Ext { public static void Twice(this string value) { } }\n";

        private static string Fixture(string members) =>
            Prelude +
            "    public static unsafe class FixtureValidation\n    {\n" +
            "        private static void Used() { }\n        private static void Used(int value) { }\n" +
            "        private static void Noop() { }\n        private static T Id<T>(T value) => value;\n" +
            "        private static int Sum((int, int) pair) => pair.Item1 + pair.Item2;\n" +
            "        private static void Arr(int[] values) { }\n        private static void Ptr(int* value) { }\n" +
            "        private static void Nullable(int? value) { }\n" +
            "        private static void Run(Action action) => action();\n        private static void Run(int value) { }\n" +
            "        private static void RunMany(Action action, int mode = 0, params int[] rest) => action();\n" +
            members + "\n    }\n}\n";

        [Fact]
        public void EveryMethodGroupConversionFormIsRecordedWithItsResolvedTarget()
        {
            var cases = new (string Members, string[] Targets)[]
            {
                ("public static void Validate() { Action a = Used; }", new[] { "M:Fixture.FixtureValidation.Used" }),
                ("public static void Validate() { var a = (Action)Used; }", new[] { "M:Fixture.FixtureValidation.Used" }),
                ("public static void Validate() { var a = (Action)Holder.Used; }", new[] { "M:Fixture.Holder.Used" }),
                ("public static void Validate() { var a = new Action(Used); }", new[] { "M:Fixture.FixtureValidation.Used" }),
                ("public static void Validate() { ValidationDelegate d = Used; }", new[] { "M:Fixture.FixtureValidation.Used" }),
                ("public static void Validate() { var d = (ValidationDelegate)Used; var a = (Action)(Used); }", new[] { "M:Fixture.FixtureValidation.Used" }),
                ("public static void Validate() { var f = (Func<int, int>)Id<int>; var s = (Func<(int, int), int>)Sum; }", new[] { "M:Fixture.FixtureValidation.Id``1(``0)~``0{System.Int32}", "M:Fixture.FixtureValidation.Sum(System.ValueTuple{System.Int32,System.Int32})~System.Int32" }),
                ("public static void Validate() { Action a = @Used; Action b = (Action)@Used; }", new[] { "M:Fixture.FixtureValidation.Used" }),
                ("public static void Validate() { var many = new Action[] { Used, Noop }; }", new[] { "M:Fixture.FixtureValidation.Noop", "M:Fixture.FixtureValidation.Used" }),
                ("public static void Validate() { var many = new List<Action> { Used }; }", new[] { "M:Fixture.FixtureValidation.Used" }),
                ("public static void Validate(bool c) { Action a = c ? Used : Noop; }", new[] { "M:Fixture.FixtureValidation.Noop", "M:Fixture.FixtureValidation.Used" }),
                ("public static void Validate() { Run(action: Used); RunMany(Used); Task.Run(Used); }", new[] { "M:Fixture.FixtureValidation.Used" }),
                ("public static void Validate() { void Local() { } Action a = Local; }", new[] { "L:M:Fixture.FixtureValidation.Validate|Local" }),
                ("public static void Validate() { Action a = Outer.Inner.Deep; IProbe p = new Probe(); Action b = p.Probe; }", new[] { "M:Fixture.IProbe.Probe", "M:Fixture.Outer.Inner.Deep" }),
                ("public static void Validate() { Action a = \"x\".Twice; }", new[] { "M:Fixture.Ext.Twice(System.String)" }),
            };
            foreach (var (members, targets) in cases)
            {
                var lines = EntryLines(members);
                Assert.Equal(targets, lines.Select(line => line.Split('\t')[3]).Distinct().OrderBy(t => t, StringComparer.Ordinal).ToArray());
                Assert.All(lines, line => Assert.StartsWith("unit\t" + FixturePath + "\tM:Fixture.FixtureValidation.Validate", line));
            }
        }

        [Fact]
        public void TargetIdentityIsDistinctForEveryOverloadAndShape()
        {
            var lines = EntryLines(
                "public static void Validate() {\n" +
                "    Action a = Used; Action<int> b = Used; Func<int, int> c = Id<int>; Func<string, string> d = Id<string>;\n" +
                "    Func<(int, int), int> e = Sum; Action<int[]> f = Arr; Action<int?> g = Nullable;\n" +
                "    PointerDelegate h = Ptr; }");
            var targets = lines.Select(line => line.Split('\t')[3]).OrderBy(t => t, StringComparer.Ordinal).ToArray();
            var expected = new[]
            {
                "M:Fixture.FixtureValidation.Arr(System.Int32[])",
                "M:Fixture.FixtureValidation.Id``1(``0)~``0{System.Int32}",
                "M:Fixture.FixtureValidation.Id``1(``0)~``0{System.String}",
                "M:Fixture.FixtureValidation.Nullable(System.Nullable{System.Int32})",
                "M:Fixture.FixtureValidation.Ptr(System.Int32*)",
                "M:Fixture.FixtureValidation.Sum(System.ValueTuple{System.Int32,System.Int32})~System.Int32",
                "M:Fixture.FixtureValidation.Used",
                "M:Fixture.FixtureValidation.Used(System.Int32)",
            };
            Assert.Equal(string.Join("\n", expected), string.Join("\n", targets));
        }

        [Fact]
        public void NonConversionsAndOutOfContractFormsProduceNoEntry()
        {
            var members =
                "private static int Foo() => 1;\n" +
                "public static void Validate(int mode = 0) {\n" +
                "    Run(1); var c = Foo(); Action a = () => Used(); Action b = delegate { Noop(); };\n" +
                "    typeof(FixtureValidation).GetMethod(\"Noop\").Invoke(null, null);\n" +
                "    var d = Delegate.CreateDelegate(typeof(Action), typeof(FixtureValidation).GetMethod(\"Noop\")); }";
            Assert.Empty(EntryLines(members));
        }

        [Fact]
        public void DelegateFactoriesAreRecordedWhereTheyAreRead()
        {
            const string make = "private static Action Make() => null;\n";
            var cases = new (string Members, string[] Targets)[]
            {
                (make + "public static void Validate() { Action run = Make(); run(); }", new[] { "M:Fixture.FixtureValidation.Make~System.Action!call" }),
                (make + "public static void Validate() { var run = Make(); Make()(); }", new[] { "M:Fixture.FixtureValidation.Make~System.Action!call" }),
                (make + "public static void Validate() { Action run = () => Make()(); }", new[] { "M:Fixture.FixtureValidation.Make~System.Action!call" }),
                ("public static void Validate() { Action Make() => null; Action run = Make(); }", new[] { "L:M:Fixture.FixtureValidation.Validate|Make!call" }),
                ("private static Action Selected => null;\npublic static void Validate() { Action run = Selected; run(); }", new[] { "M:Fixture.FixtureValidation.get_Selected~System.Action!call" }),
                ("private static ValidationDelegate Make() => null;\npublic static void Validate() { var run = Make(); }", new[] { "M:Fixture.FixtureValidation.Make~Fixture.ValidationDelegate!call" }),
                ("private static Action[] Make() => null;\npublic static void Validate() { foreach (var run in Make()) run(); }", new[] { "M:Fixture.FixtureValidation.Make~System.Action[]!call" }),
                ("private static IEnumerable<(string, Action)> Make() => null;\npublic static void Validate() { foreach (var (_, run) in Make()) run(); }", new[] { "M:Fixture.FixtureValidation.Make~System.Collections.Generic.IEnumerable{System.ValueTuple{System.String,System.Action}}!call" }),
                ("public static void Validate(Action value) { var run = Id(value); }", new[] { "M:Fixture.FixtureValidation.Id``1(``0)~``0{System.Action}!call" }),
                ("private static class Box<TItem> { public sealed class Inner { } }\nprivate static Box<Action>.Inner Make() => null;\npublic static void Validate() { var value = Make(); }", new[] { "M:Fixture.FixtureValidation.Make~Fixture.FixtureValidation.Box{System.Action}.Inner!call" }),
                ("private static T Make<T>() where T : class, IComparable<T>, IEnumerable<Action> => null;\npublic static void Validate<T>() where T : class, IComparable<T>, IEnumerable<Action> { var value = Make<T>(); }", new[] { "M:Fixture.FixtureValidation.Make``1~``0{M:Fixture.FixtureValidation.Validate``1:``0}!call" }),
            };
            foreach (var (members, targets) in cases)
            {
                var lines = EntryLines(members);
                Assert.Equal(targets, lines.Select(line => line.Split('\t')[3]).ToArray());
                Assert.All(lines, line => Assert.StartsWith("unit\t" + FixturePath + "\tM:Fixture.FixtureValidation.Validate", line));
            }
        }

        [Theory]
        [InlineData("private static Action Make() => null;", "Make()", "Action run = Noop; run();")]
        [InlineData("private static Action Make() => null;", "Make()", "Noop();")]
        [InlineData("private static Action Make() => null;", "Make()", "Action run = () => { }; run();")]
        [InlineData("private static Action Make() => null;", "Make()", "Func<Action> ignored = Make; Action run = () => { }; run();")]
        [InlineData("private static Action Selected => null;", "Selected", "_ = nameof(Selected); Action run = () => { }; run();")]
        [InlineData("private static Delegate Make() => null;", "(Action)Make()", "Action run = () => { }; run();")]
        [InlineData("private static MulticastDelegate Make() => null;", "(Action)Make()", "Action run = () => { }; run();")]
        [InlineData("private static T Make<T>() where T : Delegate => null;", "(Action)(Delegate)Make<T>()", "Action run = () => { }; run();")]
        public void ReplacingADelegateFactoryBreaksTheManifest(string factory, string read, string replacement)
        {
            var generic = factory.Contains("<T>", StringComparison.Ordinal) ? "<T>() " + factory.Substring(factory.IndexOf("where", StringComparison.Ordinal)).Split('=')[0] : "() ";
            string Members(string body) =>
                factory + "\npublic static void Validate" + generic + "{ " + body + " }";
            var original = Members("Action run = " + read + "; run();");
            var manifest = Manifest(EntryLines(original));
            Assert.DoesNotContain(Run(new[] { (FixturePath, Fixture(original)) }, manifest), IsError);
            Assert.Contains(Run(new[] { (FixturePath, Fixture(Members(replacement))) }, manifest), d => d.Id == "TERUNDT001");
        }

        [Theory]
        [InlineData("Fixture.Parts.Make()", "M:Fixture.Parts.Make~System.Action!call")]
        [InlineData("\"x\".Bind()", "M:Fixture.Parts.Bind(System.String)~System.Action!call")]
        public void PartialFactoriesImplementedInValidationSourcesAreRecorded(string read, string target)
        {
            const string definition =
                "namespace Fixture { public static partial class Parts {\n" +
                "    public static partial System.Action Make();\n    public static partial System.Action Bind(this string value); } }";
            const string implementation =
                "namespace Fixture { public static partial class Parts {\n" +
                "    public static partial System.Action Make() => null;\n    public static partial System.Action Bind(this string value) => null; } }";
            string[] Targets(string implementationPath) =>
                Run(
                    new[]
                    {
                        ("Packages/fixture/Runtime/Parts.cs", definition),
                        (implementationPath, implementation),
                        (FixturePath, Fixture("public static void Validate() { Action run = " + read + "; }")),
                    },
                    manifest: null,
                    emit: true)
                .Where(d => d.Id == "TERUNDT900")
                .Select(d => d.GetMessage().Split('\t')[3])
                .ToArray();
            Assert.Equal(new[] { target }, Targets("Packages/fixture/Tests/Unit/Parts.cs"));
            Assert.Empty(Targets("Packages/fixture/Runtime/Parts.Implementation.cs"));
        }

        [Fact]
        public void StoredDelegatePropertiesAndForeignFactoriesProduceNoEntry()
        {
            Assert.Empty(EntryLines(
                "private static Action Stored { get; set; }\n" +
                "private static Action Computed { get => null; set { } }\n" +
                "private sealed class Case<T> { public Func<T> Run { get; set; } }\n" +
                "public static void Validate(Action value) {\n" +
                "    Stored = value; Computed = value; Stored();\n" +
                "    var stored = new Case<int> { Run = null }.Run;\n" +
                "    var bound = Delegate.CreateDelegate(typeof(Action), typeof(FixtureValidation).GetMethod(\"Noop\")); }"));
            const string product = "namespace Product { public static class Source { public static System.Action Make() => null; } }";
            var result = Run(
                new[]
                {
                    ("Packages/fixture/Runtime/Source.cs", product),
                    (FixturePath, Fixture("public static void Validate() { Action run = Product.Source.Make(); }")),
                },
                manifest: null,
                emit: true);
            Assert.DoesNotContain(result, diagnostic => diagnostic.Id == "TERUNDT900");
        }

        [Fact]
        public void FilesOutsideTheValidationScopeAreIgnored()
        {
            var result = Run(new[] { ("Packages/fixture/Runtime/Product.cs", Fixture("public static void Validate() { Action a = Used; }")) }, manifest: "", emit: true);
            Assert.DoesNotContain(result, diagnostic => diagnostic.Id == "TERUNDT900");
            Assert.DoesNotContain(result, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        }

        [Fact]
        public void RuleEAcceptsAnExactManifestAndRejectsEveryMismatch()
        {
            var source = Fixture("public static void Validate() { Action a = Used; Action b = Used; Action c = Noop; }");
            var used = "unit\t" + FixturePath + "\tM:Fixture.FixtureValidation.Validate\tM:Fixture.FixtureValidation.Used\t2";
            var noop = "unit\t" + FixturePath + "\tM:Fixture.FixtureValidation.Validate\tM:Fixture.FixtureValidation.Noop\t1";
            var exact = Manifest(noop, used);
            Assert.DoesNotContain(Run(new[] { (FixturePath, source) }, exact), IsError);

            var cases = new Dictionary<string, string>
            {
                ["missing entry"] = Manifest(used),
                ["extra entry"] = Manifest(noop, used, "unit\t" + FixturePath + "\tM:Fixture.FixtureValidation.Validate\tM:Fixture.Holder.Used\t1"),
                ["changed count"] = Manifest(noop, used.Replace("\t2", "\t1")),
                ["stale file"] = Manifest(noop, used, "unit\tPackages/fixture/Tests/Unit/Gone.cs\tM:Fixture.Gone.Validate\tM:Fixture.Gone.Used\t1"),
            };
            foreach (var pair in cases)
            {
                Assert.True(Run(new[] { (FixturePath, source) }, pair.Value).Any(d => d.Id == "TERUNDT001"), pair.Key);
            }
            Assert.Contains(Run(new[] { (FixturePath, source) }, manifest: null), d => d.Id == "TERUNDT001");
        }

        [Fact]
        public void RuleEComparesOnlyTheEntriesOfTheCompilingVariant()
        {
            var source = Fixture(
                "public static void Validate() {\n#if MANAGER_PRODUCTION_BOUNDARY\n    Action a = Noop;\n#else\n    Action a = Used;\n#endif\n}");
            var manifest = Manifest(
                "unit\t" + FixturePath + "\tM:Fixture.FixtureValidation.Validate\tM:Fixture.FixtureValidation.Used\t1",
                "unit-manager\t" + FixturePath + "\tM:Fixture.FixtureValidation.Validate\tM:Fixture.FixtureValidation.Noop\t1");
            Assert.DoesNotContain(Run(new[] { (FixturePath, source) }, manifest, variant: "unit"), IsError);
            Assert.DoesNotContain(Run(new[] { (FixturePath, source) }, manifest, variant: "unit-manager", symbols: new[] { "MANAGER_PRODUCTION_BOUNDARY" }), IsError);
        }

        [Fact]
        public void IdentityProblemsFailWithTerundt002()
        {
            var source = Fixture("public static void Validate() { }");
            var outside = Path.Combine(Path.GetTempPath(), "elsewhere", "Packages", "fixture", "Tests", "Unit", "Fixture.cs");
            Assert.Contains(Run(new[] { (FixturePath, source) }, "", root: null), d => d.Id == "TERUNDT002");
            Assert.Contains(Run(new[] { (FixturePath, source) }, "", variant: "runtime-unknown"), d => d.Id == "TERUNDT002");
            Assert.DoesNotContain(Run(new[] { (FixturePath, source) }, "", variant: "runtime-native"), d => d.Id == "TERUNDT002");
            Assert.Contains(Run(new[] { (FixturePath, source) }, "", variant: null), d => d.Id == "TERUNDT002");
            Assert.Contains(Run(new[] { (FixturePath, source), (FixturePath, source) }, ""), d => d.Id == "TERUNDT002");
            Assert.Contains(RunAbsolute(new[] { (outside, source) }, ""), d => d.Id == "TERUNDT002");
        }

        [Fact]
        public void EmitModeReportsEntriesWithoutComparingTheManifest()
        {
            var result = Run(new[] { (FixturePath, Fixture("public static void Validate() { Action a = Used; }")) }, manifest: null, emit: true);
            Assert.DoesNotContain(result, d => d.Id == "TERUNDT001");
            Assert.Contains(result, d => d.Id == "TERUNDT900"
                && d.GetMessage() == "unit\t" + FixturePath + "\tM:Fixture.FixtureValidation.Validate\tM:Fixture.FixtureValidation.Used\t1");
        }

        [Fact]
        public void EmitModeRequiresGeneratorAuthorization()
        {
            var result = Run(
                new[] { (FixturePath, Fixture("public static void Validate() { Action a = Used; }")) },
                manifest: null,
                emit: true,
                emitAuthorized: false);
            Assert.Contains(result, diagnostic => diagnostic.Id == "TERUNDT002"
                && diagnostic.GetMessage().Contains("dedicated generator authorization property", StringComparison.Ordinal));
            Assert.DoesNotContain(result, diagnostic => diagnostic.Id == "TERUNDT900");
        }

        [Fact]
        public void MalformedManifestsFailClosedWithTerundt003()
        {
            var source = Fixture("public static void Validate() { Action a = Used; }");
            var good = "unit\t" + FixturePath + "\tM:Fixture.FixtureValidation.Validate\tM:Fixture.FixtureValidation.Used\t1";
            var other = "unit\t" + FixturePath + "\tM:Fixture.FixtureValidation.Zeta\tM:Fixture.FixtureValidation.Used\t1";
            var cases = new Dictionary<string, string>
            {
                ["wrong column count"] = good.Replace("\t1", "") + "\n",
                ["empty field"] = good.Replace("\tM:Fixture.FixtureValidation.Validate", "\t") + "\n",
                ["zero count"] = good.Replace("\t1", "\t0") + "\n",
                ["negative count"] = good.Replace("\t1", "\t-1") + "\n",
                ["leading zero count"] = good.Replace("\t1", "\t01") + "\n",
                ["non-numeric count"] = good.Replace("\t1", "\tx") + "\n",
                ["unknown variant"] = good.Replace("unit\t", "runtime-unknown\t") + "\n",
                ["malformed member"] = good.Replace("\tM:Fixture.FixtureValidation.Validate", "\tValidate") + "\n",
                ["malformed target"] = good.Replace("\tM:Fixture.FixtureValidation.Used", "\tUsed") + "\n",
                ["duplicate key"] = good + "\n" + good + "\n",
                ["unsorted"] = other + "\n" + good + "\n",
                ["crlf"] = good + "\r\n",
                ["missing final lf"] = good,
            };
            foreach (var pair in cases)
            {
                Assert.True(Run(new[] { (FixturePath, source) }, pair.Value).Any(d => d.Id == "TERUNDT003"), pair.Key);
            }
            Assert.DoesNotContain(Run(new[] { (FixturePath, source) }, good + "\n"), IsError);
        }

        private static bool IsError(Diagnostic diagnostic) => diagnostic.Severity == DiagnosticSeverity.Error;

        private static string Manifest(params string[] lines) =>
            string.Concat(lines.OrderBy(line => line, StringComparer.Ordinal).Select(line => line + "\n"));

        private static string[] EntryLines(string members) =>
            Run(new[] { (FixturePath, Fixture(members)) }, manifest: null, emit: true)
                .Where(d => d.Id == "TERUNDT900")
                .Select(d => d.GetMessage())
                .OrderBy(line => line, StringComparer.Ordinal)
                .ToArray();

        private static ImmutableArray<Diagnostic> Run(
            (string Path, string Text)[] sources,
            string manifest,
            string variant = "unit",
            bool emit = false,
            string root = "<default>",
            string[] symbols = null,
            bool emitAuthorized = true) =>
            RunAbsolute(
                sources.Select(source => (Path.Combine(Root, source.Path.Replace('/', Path.DirectorySeparatorChar)), source.Text)).ToArray(),
                manifest, variant, emit, root == "<default>" ? Root : root, symbols, emitAuthorized);

        private static ImmutableArray<Diagnostic> RunAbsolute(
            (string Path, string Text)[] sources,
            string manifest,
            string variant = "unit",
            bool emit = false,
            string root = "<default>",
            string[] symbols = null,
            bool emitAuthorized = true)
        {
            var parse = new CSharpParseOptions(LanguageVersion.CSharp9, preprocessorSymbols: symbols ?? Array.Empty<string>());
            var trees = sources.Select(source => CSharpSyntaxTree.ParseText(source.Text, parse, source.Path)).ToArray();
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path));
            var compilation = CSharpCompilation.Create(
                "DelegateTargetFixture", trees, references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
            var properties = new Dictionary<string, string>();
            if (root != null)
            {
                properties["build_property.FoxDelegateTargetsRepoRoot"] = root == "<default>" ? Root : root;
            }
            if (variant != null)
            {
                properties["build_property.FoxDelegateTargetsVariant"] = variant;
            }
            properties["build_property.FoxDelegateTargetsEmit"] = emit ? "true" : "false";
            properties["build_property.FoxDelegateTargetsEmitAuthorized"] = emit && emitAuthorized ? "true" : "false";
            var additional = manifest == null
                ? ImmutableArray<AdditionalText>.Empty
                : ImmutableArray.Create<AdditionalText>(new ManifestText(Path.Combine(Root, "Scripts", "validation", "source_text_delegate_targets.tsv"), manifest));
            var options = new AnalyzerOptions(additional, new GlobalOptionsProvider(properties));
            return compilation
                .WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new DelegateTargetManifestAnalyzer()), options)
                .GetAnalyzerDiagnosticsAsync(CancellationToken.None)
                .GetAwaiter()
                .GetResult();
        }

        private sealed class ManifestText : AdditionalText
        {
            private readonly string _text;

            public ManifestText(string path, string text)
            {
                Path = path;
                _text = text;
            }

            public override string Path { get; }

            public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(_text);
        }

        private sealed class GlobalOptionsProvider : AnalyzerConfigOptionsProvider
        {
            private readonly AnalyzerConfigOptions _global;

            public GlobalOptionsProvider(Dictionary<string, string> values) => _global = new DictionaryOptions(values);

            public override AnalyzerConfigOptions GlobalOptions => _global;

            public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => DictionaryOptions.Empty;

            public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => DictionaryOptions.Empty;
        }

        private sealed class DictionaryOptions : AnalyzerConfigOptions
        {
            public static readonly DictionaryOptions Empty = new DictionaryOptions(new Dictionary<string, string>());
            private readonly Dictionary<string, string> _values;

            public DictionaryOptions(Dictionary<string, string> values) => _values = values;

            public override bool TryGetValue(string key, out string value) => _values.TryGetValue(key, out value);
        }
    }
}
