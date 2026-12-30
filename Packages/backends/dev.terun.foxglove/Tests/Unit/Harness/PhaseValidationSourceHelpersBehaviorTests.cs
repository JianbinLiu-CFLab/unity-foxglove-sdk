// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Behavior coverage for shared Phase validation source helpers.

using System;
using System.IO;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class PhaseValidationSourceHelpersBehaviorTests
    {
        private const string PackageJsonPath = "Packages/backends/dev.terun.foxglove/package.json";

        [Fact]
        public void RequiredReaderDelegateReturnsExactBytesAndRejectsMissingPaths()
        {
            Func<string, string> reader = PhaseValidationSourceHelpers.ReadRequiredRepoText;
            var root = PhaseValidationSourceHelpers.FindRequiredRepoRoot();
            var expected = File.ReadAllText(Path.Combine(root, PackageJsonPath.Replace('/', Path.DirectorySeparatorChar)));
            Assert.Equal(expected, reader(PackageJsonPath));
            Assert.Throws<FileNotFoundException>(() => reader("Packages/fixture/missing.txt"));
        }

        [Fact]
        public void SharedReaderAndSourceMethodDelegatesReturnBehavioralResults()
        {
            var source = "public class Fixture { public void Target() { } }";
            Func<string, string, string> sourceMethod = PhaseValidationSourceHelpers.SourceMethod;
            Func<string, string, string, bool> sourceMethodContains = PhaseValidationSourceHelpers.SourceMethodContains;
            Func<string, string, string[], string> sourceMethodWithSymbols =
                (text, method, symbols) => PhaseValidationSourceHelpers.SourceMethodWithPreprocessorSymbols(text, method, symbols);
            Assert.Contains("Target", sourceMethod(source, "Target"), StringComparison.Ordinal);
            Assert.True(sourceMethodContains(source, "Target", "Target"));
            Assert.Contains("Target", sourceMethodWithSymbols(source, "Target", new[] { "UNITY_EDITOR" }), StringComparison.Ordinal);

            Func<string> replayReader = PhaseValidationSourceHelpers.ReadReplayControllerSources;
            Func<string> logReader = PhaseValidationSourceHelpers.ReadFoxgloveLogSourceGeneratorSources;
            Func<string> editorReader = PhaseValidationSourceHelpers.ReadFoxgloveManagerEditorSources;
            Func<string> bridgeReader = PhaseValidationSourceHelpers.ReadRos2BridgeRuntimeSources;
            Func<string> serviceReader = PhaseValidationSourceHelpers.ReadFoxgloveServiceHubSources;
            Assert.NotEmpty(replayReader());
            Assert.NotEmpty(logReader());
            Assert.NotEmpty(editorReader());
            Assert.NotEmpty(bridgeReader());
            Assert.NotEmpty(serviceReader());

            Func<string, string> pythonReader = PhaseValidationSourceHelpers.ReadSplitPythonSource;
            Func<string, string> pythonPathReader = PhaseValidationSourceHelpers.ReadSplitPythonSourcePath;
            var pythonPath = Path.Combine(
                PhaseValidationSourceHelpers.FindRequiredRepoRoot(),
                "Scripts/smoke/websocket/phase185_terun_messagepack_probe.py".Replace('/', Path.DirectorySeparatorChar));
            Assert.NotEmpty(pythonReader("Scripts/smoke/websocket/phase185_terun_messagepack_probe.py"));
            Assert.NotEmpty(pythonPathReader(pythonPath));

            Func<string, string[], string> registeredReader =
                (facade, fragments) => PhaseValidationSourceHelpers.ReadRegisteredCSharpSource(facade, fragments);
            Assert.NotEmpty(registeredReader(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/TerunInputRouter.cs",
                new[]
                {
                    "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/Decomposed/TerunInputRouter/Dispatch.cs",
                    "Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/Decomposed/TerunInputRouter/Lifetime.cs",
                }));

            PhaseValidationSourceHelpers.ReadRegisteredCSharpSource(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/TerunGenerationModelValidator.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/Decomposed/TerunGenerationModelValidator/ValidationRules.cs",
                "Packages/backends/dev.terun.foxglove/Editor/Shared/TerunDescriptor/Decomposed/TerunGenerationModelValidator/ValidationTopology.cs");
        }

        [Theory]
        [InlineData("from . import live\n", new[] { "LIVE_SECTION" }, new[] { "ORPHAN_SECTION" })]
        [InlineData("from . import (\n    live,\n)\n", new[] { "LIVE_SECTION" }, new[] { "ORPHAN_SECTION" })]
        [InlineData("from . import \\\n    live\n", new[] { "LIVE_SECTION" }, new[] { "ORPHAN_SECTION" })]
        [InlineData("from . import live # comment \\\nfrom . import other\n", new[] { "LIVE_SECTION", "OTHER_SECTION" }, new[] { "ORPHAN_SECTION" })]
        [InlineData("value = \\\n    1\nfrom . import live\n", new[] { "LIVE_SECTION" }, new[] { "ORPHAN_SECTION" })]
        [InlineData("from . import live; from . import other\n", new[] { "LIVE_SECTION", "OTHER_SECTION" }, new[] { "ORPHAN_SECTION" })]
        [InlineData("from . import match\n", new[] { "MATCH_SECTION" }, new[] { "ORPHAN_SECTION" })]
        [InlineData("from . import case\nfrom . import type\n", new[] { "CASE_SECTION", "TYPE_SECTION" }, new[] { "ORPHAN_SECTION" })]
        [InlineData("if TYPE_CHECKING:\n    from . import missing\nfrom . import live\n", new[] { "LIVE_SECTION" }, new[] { "ORPHAN_SECTION" })]
        [InlineData("\"\"\"\nfrom . import missing\n\"\"\"\nfrom . import live\n", new[] { "LIVE_SECTION" }, new[] { "ORPHAN_SECTION" })]
        [InlineData("text = \"from . import missing\"\nfrom . import live\n", new[] { "LIVE_SECTION" }, new[] { "ORPHAN_SECTION" })]
        public void SplitPythonSourceReaderFollowsDeclaredExportsAndValidSyntax(string initSource, string[] expected, string[] excluded)
        {
            var (root, facade) = CreateSplitPythonFixture(initSource);
            try
            {
                var sections = PhaseValidationSourceHelpers.ReadSplitPythonSourcePath(facade)
                    .Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var marker in expected)
                    Assert.Contains(marker, sections);
                foreach (var marker in excluded)
                    Assert.DoesNotContain(marker, sections);
            }
            finally
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
        }

        [Theory]
        [InlineData("from . import live\nfrom . import live\n")]
        [InlineData("from . import ../outside\n")]
        [InlineData("from . import class\n")]
        [InlineData("from . import live as class\n")]
        [InlineData("from . import caf\u00e9\n")]
        [InlineData("from . import live as\n")]
        [InlineData("from . import live\ntext = \"unterminated\n")]
        public void SplitPythonSourceReaderRejectsInvalidExportsAndSyntax(string initSource)
        {
            var (root, facade) = CreateSplitPythonFixture(initSource);
            try
            {
                Assert.Throws<InvalidOperationException>(() => PhaseValidationSourceHelpers.ReadSplitPythonSourcePath(facade));
            }
            finally
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public void SplitPythonSourceReaderRejectsMissingDeclaredSection()
        {
            var (root, facade) = CreateSplitPythonFixture("from . import live\nfrom . import missing\n");
            try
            {
                Assert.Throws<FileNotFoundException>(() => PhaseValidationSourceHelpers.ReadSplitPythonSourcePath(facade));
            }
            finally
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
        }

        private static (string Root, string Facade) CreateSplitPythonFixture(string initSource)
        {
            var root = Path.Combine(Path.GetTempPath(), "terun-split-python-fixture-" + Guid.NewGuid().ToString("N"));
            var package = Path.Combine(root, "fixture");
            Directory.CreateDirectory(package);
            var facade = Path.Combine(root, "fixture.py");
            File.WriteAllText(facade, "LIVE_AUTHORITY\n");
            File.WriteAllText(Path.Combine(package, "__init__.py"), initSource);
            File.WriteAllText(Path.Combine(package, "live.py"), "LIVE_SECTION\n");
            File.WriteAllText(Path.Combine(package, "other.py"), "OTHER_SECTION\n");
            File.WriteAllText(Path.Combine(package, "obsolete.py"), "ORPHAN_SECTION\n");
            File.WriteAllText(Path.Combine(package, "class.py"), "CLASS_SECTION\n");
            File.WriteAllText(Path.Combine(package, "caf\u00e9.py"), "UNICODE_SECTION\n");
            File.WriteAllText(Path.Combine(package, "case.py"), "CASE_SECTION\n");
            File.WriteAllText(Path.Combine(package, "match.py"), "MATCH_SECTION\n");
            File.WriteAllText(Path.Combine(package, "type.py"), "TYPE_SECTION\n");
            return (root, facade);
        }
    }
}
