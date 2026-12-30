// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Newtonsoft.Json.Linq;
using Xunit;
using static Unity.FoxgloveSDK.UnitTests.TestHelpers.TerunGeneratorTestHarness;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    [Trait("Domain", "Terun")]
    public sealed class TerunAggregateGenerationTests
    {
        [Fact]
        public void RoslynGeneratorLowersTerunMessageAndTerunFieldAsAggregateMembers()
        {
            const string source = @"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace Demo.Plan229B.Aggregate
{
    [TerunMessage(""/p229b/robot/status"", Hz = 10f)]
    public partial class RobotStatusMessage
    {
        [TerunField]
        public float BatteryPercent;

        [TerunField(""drive_rpm"")]
        public int DriveRpm;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";

            var run = RunGeneratorOnSource(source, "Plan229BAggregate.cs");
            Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

            var descriptor = ParseDescriptorJsonFromRun(run);
            var members = descriptor["types"]
                .SelectMany(t => t["members"])
                .ToArray();
            Assert.Equal(2, members.Length);
            Assert.All(members, m => Assert.True(m.Value<bool>("isAggregateMember")));
            Assert.Contains(members, m => m.Value<string>("memberName") == "BatteryPercent");
            Assert.Contains(members, m => m.Value<string>("memberName") == "DriveRpm"
                                          && m.Value<string>("jsonFieldName") == "drive_rpm");

            var generatedCode = run.GeneratedTrees
                .Single(t => t.FilePath.EndsWith("Demo_Plan229B_Aggregate_RobotStatusMessage_Terun.g.cs", StringComparison.Ordinal))
                .GetText()
                .ToString();
            Assert.Contains("/p229b/robot/status", generatedCode, StringComparison.Ordinal);
            Assert.Contains("drive_rpm", generatedCode, StringComparison.Ordinal);
        }

        [Fact]
        public void RoslynGeneratorEmitsAggregateMessagesAndReportsInvalidAggregateDiagnostics()
        {
            const string validAggregateSource = @"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace Demo.AggregateValid
{
    [TerunMessage(""/plan228/aggregate"", Hz = 20f)]
    public partial class TelemetryPacket
    {
        [TerunField(""x_val"")]
        public float X;

        [TerunField]
        public int Count;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";

            var validRun = RunTerunRoslynGenerator(validAggregateSource, "ValidAggregate.cs", verifyOutputCompiles: true);
            Assert.DoesNotContain(validRun.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
            var descriptor = ParseGeneratedDescriptorJson(validRun);
            var typeToken = Assert.Single(descriptor["types"]);
            var members = (JArray)typeToken["members"];
            Assert.Equal(2, members.Count);
            Assert.All(members, m => Assert.True(m.Value<bool>("isAggregateMember")));
            Assert.All(members, m => Assert.Equal("Demo.AggregateValid.TelemetryPacket", m.Value<string>("schemaName")));

            const string fieldWithoutMessageSource = @"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace Demo.AggregateErrors
{
    public partial class MissingMessageAttrHost
    {
        [TerunField]
        public float Orphan;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";
            var missingAttrRun = RunTerunRoslynGenerator(fieldWithoutMessageSource, "MissingMsgAttr.cs", verifyOutputCompiles: false);
            Assert.Contains(missingAttrRun.Diagnostics, d => d.Id == "TERUN018" && d.Severity == DiagnosticSeverity.Error);

            const string mixedAggregateSource = @"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace Demo.AggregateErrors
{
    [TerunMessage(""/plan228/mixed_agg"")]
    public partial class MixedAggregateHost
    {
        [TerunField]
        public float AggField;

        [Terun(""/plan228/mixed_agg"")]
        public float DirectField;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";
            var mixedRun = RunTerunRoslynGenerator(mixedAggregateSource, "MixedAgg.cs", verifyOutputCompiles: false);
            Assert.Contains(mixedRun.Diagnostics, d => d.Id == "TERUN019" && d.Severity == DiagnosticSeverity.Error);

            const string arrayAggregateSource = @"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace Demo.AggregateErrors
{
    [TerunMessage(""/plan228/array_agg"")]
    public partial class ArrayAggregateHost
    {
        [TerunField]
        public float[] Samples;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";
            var arrayRun = RunTerunRoslynGenerator(arrayAggregateSource, "ArrayAgg.cs", verifyOutputCompiles: false);
            Assert.Contains(arrayRun.Diagnostics, d => d.Id == "TERUN020" && d.Severity == DiagnosticSeverity.Error);

            const string duplicateJsonNameSource = @"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace Demo.AggregateErrors
{
    [TerunMessage(""/plan228/dup_agg"")]
    public partial class DuplicateJsonAggregateHost
    {
        [TerunField(""same"")]
        public float First;

        [TerunField(""same"")]
        public float Second;
    }
}
namespace UnityEngine.Scripting { public sealed class PreserveAttribute : System.Attribute { } }";
            var duplicateRun = RunTerunRoslynGenerator(duplicateJsonNameSource, "DupAgg.cs", verifyOutputCompiles: false);
            Assert.Contains(duplicateRun.Diagnostics, d => d.Id == "TERUN022" && d.Severity == DiagnosticSeverity.Error);
        }
    }
}
