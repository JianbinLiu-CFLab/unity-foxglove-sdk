// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Terun change-policy decisions and generated per-topic change tracking.

using System;
using System.IO;
using System.Linq;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    /// <summary>Verifies published samples through the policy and the compiled emitter output.</summary>
    [Trait("Domain", "Terun")]
    public sealed class TerunChangePolicyTests
    {
        /// <summary>Fixed rate, first values, changes, and heartbeat expiry produce the expected decision.</summary>
        [Theory]
        [InlineData(TerunPolicy.FixedRate, 10, true, false, 8, 0, true)]
        [InlineData(TerunPolicy.Change, 10, false, false, 0, 0, true)]
        [InlineData(TerunPolicy.Change, 10, true, false, 8, 0, false)]
        [InlineData(TerunPolicy.Change, 10, true, true, 8, 0, true)]
        [InlineData(TerunPolicy.Change, 15, true, false, 10, 5, true)]
        [InlineData(TerunPolicy.Change, 12, true, false, 10, 0, false)]
        public void PublishDecisionHonorsModeAndHeartbeat(
            TerunPolicy policy, double now, bool hasSample, bool changed, double lastPublish, double heartbeat, bool expected)
        {
            Assert.Equal(expected, TerunUpdatePolicy.ShouldPublish(policy, now, hasSample, changed, lastPublish, heartbeat));
        }

        [Theory]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity)]
        public void InvalidToleranceUsesTheSameZeroThresholdAsGeneratedSchedules(double invalid)
        {
            var contract = new TerunSchemaContractInfo("Demo", "/value", "Demo.Value", "json",
                "c", "b", "p", "Change", 10f, (float)invalid, Array.Empty<TerunSchemaFieldInfo>());
            Assert.Equal(0f, contract.Tolerance);
            Assert.True(TerunChangeHelper.FloatChanged(2f, 1f, (float)invalid));
            Assert.True(TerunChangeHelper.DoubleChanged(2d, 1d, invalid));
            Assert.False(TerunChangeHelper.DoubleChanged(2d, 2d, invalid));
        }

        /// <summary>Changes inside the tolerance and repeated NaN values do not trigger a publication.</summary>
        [Fact]
        public void ChangeComparisonSuppressesToleranceAndRepeatedNaN()
        {
            var small = TerunChangeHelper.FloatChanged(1.05f, 1f, 0.1f);
            var large = TerunChangeHelper.FloatChanged(1.2f, 1f, 0.1f);
            Assert.False(small);
            Assert.True(large);
            Assert.False(TerunUpdatePolicy.ShouldPublish(TerunPolicy.Change, 10, true, small, 8, 0));
            Assert.True(TerunUpdatePolicy.ShouldPublish(TerunPolicy.Change, 10, true, large, 8, 0));
            Assert.False(TerunChangeHelper.FloatChanged(float.NaN, float.NaN, 0f));
            Assert.False(TerunChangeHelper.DoubleChanged(double.NaN, double.NaN, 0d));
        }

        /// <summary>Policy metadata preserves explicit values and the fixed-rate constructor defaults.</summary>
        [Fact]
        public void EmitterMembersPreservePolicyMetadata()
        {
            var explicitChange = new FoxgloveSourceEmitter.TopicMember("Value", "float", "/x", 10f, "", (int)TerunPolicy.Change, 0.01f);
            Assert.Equal((int)TerunPolicy.Change, explicitChange.Policy);
            Assert.Equal(0.01f, explicitChange.Tolerance);
            Assert.Equal(10f, explicitChange.Hz);

            var defaults = new FoxgloveSourceEmitter.TopicMember("Value", "float", "/y", 10f, "");
            Assert.Equal((int)TerunPolicy.FixedRate, defaults.Policy);
            Assert.Equal(0f, defaults.Tolerance);
            Assert.Equal(10f, defaults.Hz);

            Assert.Equal(1, (int)TerunPolicy.FixedRate);
            Assert.Equal(2, (int)TerunPolicy.Change);
            Assert.False(Enum.IsDefined(typeof(TerunPolicy), 3));
            Assert.Equal(4, (int)TerunPolicy.Trigger);
        }
    }
}

namespace Unity.FoxgloveSDK.Tests.Unit.Terun
{
    public sealed partial class TerunMessagePackEmitterTests
    {
        /// <summary>Compiled topics honor per-topic history, float tolerance, NaN and string equality.</summary>
        [Fact]
        public void GeneratedChangePolicyUsesTheConfiguredTolerance()
        {
            var members = new[]
            {
                new FoxgloveSourceEmitter.TopicMember("Value", "float", "/a", 10f, "", (int)TerunPolicy.Change, 0.1f),
                new FoxgloveSourceEmitter.TopicMember("Value", "float", "/b", 10f, "", (int)TerunPolicy.Change, 0.1f),
                new FoxgloveSourceEmitter.TopicMember("Label", "string", "/c", 10f, "", (int)TerunPolicy.Change, 0f)
            };
            var generated = FoxgloveSourceEmitter.EmitClass("", "ChangePolicyFixture", members);
            var memberDeclaration = @"
namespace UnityEngine.Scripting
{
    [System.AttributeUsage(System.AttributeTargets.All)]
    public sealed class PreserveAttribute : System.Attribute { }
}

public partial class ChangePolicyFixture { public float Value; public string Label; }";
            var assembly = CompileTerunPolicyFixture(memberDeclaration, generated);
            var fixture = assembly.GetType("ChangePolicyFixture", throwOnError: true);
            var instance = Activator.CreateInstance(fixture);
            var policy = assembly.GetType("Unity.FoxgloveSDK.Components.IFoxgloveLogPolicySource", throwOnError: true);
            Assert.True(policy.IsInstanceOfType(instance));
            var shouldPublish = (Func<int, double, bool>)policy.GetMethod("FoxgloveLog_ShouldPublish")
                .CreateDelegate(typeof(Func<int, double, bool>), instance);
            var markPublished = (Action<int, double>)policy.GetMethod("FoxgloveLog_MarkPublished")
                .CreateDelegate(typeof(Action<int, double>), instance);
            var value = fixture.GetField("Value");
            var label = fixture.GetField("Label");

            value.SetValue(instance, 1f);
            Assert.True(shouldPublish(0, 0));
            markPublished(0, 0);
            Assert.True(shouldPublish(1, 0));
            markPublished(1, 0);

            value.SetValue(instance, 1.05f);
            Assert.False(shouldPublish(0, 0.01));
            Assert.False(shouldPublish(1, 0.01));
            value.SetValue(instance, 1.2f);
            Assert.True(shouldPublish(0, 0.02));
            markPublished(0, 0.02);
            Assert.False(shouldPublish(0, 0.03));
            Assert.True(shouldPublish(1, 0.03));

            value.SetValue(instance, float.NaN);
            Assert.True(shouldPublish(0, 0.04));
            markPublished(0, 0.04);
            Assert.False(shouldPublish(0, 0.05));

            label.SetValue(instance, "old");
            markPublished(2, 0);
            Assert.False(shouldPublish(2, 0.01));
            label.SetValue(instance, "new");
            Assert.True(shouldPublish(2, 0.02));
        }

        private static System.Reflection.Assembly CompileTerunPolicyFixture(string declaration, string generated)
        {
            var compilation = CSharpCompilation.Create("TerunChangePolicyFixture_" + Guid.NewGuid().ToString("N"),
                GeneratedPublishSyntaxTrees(declaration, generated), DynamicCompilationReferences(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var image = new MemoryStream();
            var result = compilation.Emit(image);
            Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
            image.Position = 0;
            return AssemblyLoadContext.Default.LoadFromStream(image);
        }
    }
}
