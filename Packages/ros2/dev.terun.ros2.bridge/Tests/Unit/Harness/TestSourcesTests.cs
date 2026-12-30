// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2Bridge.Tests/Unit/Harness
// Purpose: Behavioral tests for TestSources decomposed source loading.

using System;
using System.IO;
using Xunit;

namespace Unity2Foxglove.Ros2Bridge.UnitTests.Harness
{
    public sealed class TestSourcesTests
    {
        [Fact]
        public void TextLoadsOrderedSectionsWhenMarkerMatchesDirectory()
        {
            var root = CreateFixture(
                facade: "/// <remarks>Phase192 source sections: Second.cs, First.cs</remarks>\nclass Facade {}\n",
                ("First.cs", "class First {}\n"),
                ("Second.cs", "class Second {}\n"));
            try
            {
                var facade = "/// <remarks>Phase192 source sections: Second.cs, First.cs</remarks>\nclass Facade {}\n";
                var expected = facade + Environment.NewLine + "class Second {}\n" + Environment.NewLine + "class First {}\n";
                Assert.Equal(expected, TestSources.Text(root, "Demo.cs"));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public void TextFailsClosedWithoutSectionMarker()
        {
            var root = CreateFixture(
                facade: "class Facade {}\n",
                ("Part.cs", "class Part {}\n"));
            try
            {
                Assert.Throws<InvalidDataException>(() => TestSources.Text(root, "Demo.cs"));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public void TextFailsClosedOnDuplicateMissingOrExtraSectionNames()
        {
            var duplicateRoot = CreateFixture(
                facade: "/// <remarks>Phase192 source sections: Part.cs, Part.cs</remarks>\n",
                ("Part.cs", "class Part {}\n"));
            var missingRoot = CreateFixture(
                facade: "/// <remarks>Phase192 source sections: Part.cs, Missing.cs</remarks>\n",
                ("Part.cs", "class Part {}\n"));
            var extraRoot = CreateFixture(
                facade: "/// <remarks>Phase192 source sections: Part.cs</remarks>\n",
                ("Part.cs", "class Part {}\n"),
                ("Extra.cs", "class Extra {}\n"));
            try
            {
                Assert.Throws<InvalidDataException>(() => TestSources.Text(duplicateRoot, "Demo.cs"));
                Assert.Throws<InvalidDataException>(() => TestSources.Text(missingRoot, "Demo.cs"));
                Assert.Throws<InvalidDataException>(() => TestSources.Text(extraRoot, "Demo.cs"));
            }
            finally
            {
                Directory.Delete(duplicateRoot, recursive: true);
                Directory.Delete(missingRoot, recursive: true);
                Directory.Delete(extraRoot, recursive: true);
            }
        }

        private static string CreateFixture(string facade, params (string Name, string Content)[] sections)
        {
            var root = Directory.CreateTempSubdirectory("bridge-test-sources-").FullName;
            File.WriteAllText(Path.Combine(root, "Demo.cs"), facade);
            var dir = Path.Combine(root, "Decomposed", "Demo");
            Directory.CreateDirectory(dir);
            foreach (var (name, content) in sections)
                File.WriteAllText(Path.Combine(dir, name), content);
            return root;
        }
    }
}
