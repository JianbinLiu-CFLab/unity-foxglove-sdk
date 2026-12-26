// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.Terun
{
    public sealed partial class TerunDeclarationModelTests
    {
        [Fact]
        public void RoslynAttributeDataExposesTerunFlowConstant()
        {
            var compilation = CreateCompilation(@"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    public partial class CommandInput
    {
        private const TerunFlow Inbound = TerunFlow.Subscribe;

        [Terun(""/phase157/cmd_vel"", Mode = Inbound)]
        private float _incomingVelocity;
    }
}");
            Assert.DoesNotContain(
                compilation.GetDiagnostics(),
                diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
            var member = compilation.GetTypeByMetadataName("Demo.CommandInput")
                .GetMembers("_incomingVelocity")
                .Single();
            var mode = member.GetAttributes()
                .Single()
                .NamedArguments
                .Single(argument => argument.Key == "Mode")
                .Value;

            Assert.Equal(2, Convert.ToInt32(mode.Value));
        }



        [Fact]
        public void RoslynGeneratorRejectsInvalidDeclaredEncoding()
        {
            var result = RunGenerator(@"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    public partial class WireState
    {
        [Terun(""/phase175/wire_state"", Encoding = (TerunEncoding)99)]
        private int _count;
    }
}");

            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == "TERUN602");
        }

        [Fact]
        public void RoslynGeneratorRejectsTriggerWithExplicitHzUsingReservedDiagnostic()
        {
            var result = RunGenerator(@"
using Terun;
using Unity.FoxgloveSDK.Components;
using static Terun.TerunPolicy;

namespace Demo
{
    public partial class TriggerState
    {
        [Terun(""/phase184/trigger"", Policy = Trigger, Hz = 10f)]
        private int _count;
    }
}");

            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == "TERUN609");
            Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Id == "TERUN000");
        }

        [Theory]
        [InlineData("0f")]
        [InlineData("-1f")]
        [InlineData("float.NaN")]
        [InlineData("float.PositiveInfinity")]
        public void RoslynGeneratorRejectsTriggerWithEveryExplicitHzValue(string hzExpression)
        {
            var result = RunGenerator(@"
using Terun;
using Unity.FoxgloveSDK.Components;
using static Terun.TerunPolicy;

namespace Demo
{
    public partial class TriggerState
    {
        [Terun(""/phase184/trigger"", Policy = Trigger, Hz = " + hzExpression + @")]
        private int _count;
    }
}");

            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == "TERUN609");
        }

        [Fact]
        public void RoslynGeneratorSupportsZeroArgumentBoolMethodOnlyIf()
        {
            var result = RunGenerator(@"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    public partial class ConditionalState
    {
        private bool CanSend() => true;

        [Terun(""/phase184/conditional"", OnlyIf = nameof(CanSend))]
        private int _count;
    }
}");
            var generated = result.GeneratedTrees
                .Select(tree => tree.GetText().ToString())
                .Single(text => text.Contains("partial class ConditionalState", StringComparison.Ordinal));

            Assert.DoesNotContain(
                result.Diagnostics,
                diagnostic => diagnostic.Id == "TERUN015" || diagnostic.Id == "TERUN016");
            Assert.Contains("CanSend()", generated, StringComparison.Ordinal);
        }

        [Fact]
        public void RoslynGeneratorCompilesEveryAccessibleInheritedOnlyIfShape()
        {
            const string source = @"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace UnityEngine.Scripting
{
    [System.AttributeUsage(System.AttributeTargets.All)]
    public sealed class PreserveAttribute : System.Attribute { }
}

namespace Demo
{
    public class ConditionalBase
    {
        public bool PublicField;
        protected bool ProtectedProperty => true;
        protected internal bool ProtectedInternalMethod() => true;
        internal bool InternalField;
        private protected bool PrivateProtectedProperty => true;
    }

    public partial class ConditionalState : ConditionalBase
    {
        private bool CurrentPrivateMethod() => true;

        [Terun(""/phase184/conditional/public-field"", OnlyIf = ""PublicField"",
            Mode = TerunFlow.Subscribe, Encoding = TerunEncoding.JSON)]
        private int _publicField;

        [Terun(""/phase184/conditional/protected-property"", OnlyIf = ""ProtectedProperty"",
            Mode = TerunFlow.Subscribe, Encoding = TerunEncoding.JSON)]
        private int _protectedProperty;

        [Terun(""/phase184/conditional/protected-internal-method"", OnlyIf = ""ProtectedInternalMethod"",
            Mode = TerunFlow.Subscribe, Encoding = TerunEncoding.JSON)]
        private int _protectedInternalMethod;

        [Terun(""/phase184/conditional/internal-field"", OnlyIf = ""InternalField"",
            Mode = TerunFlow.Subscribe, Encoding = TerunEncoding.JSON)]
        private int _internalField;

        [Terun(""/phase184/conditional/private-protected-property"", OnlyIf = ""PrivateProtectedProperty"",
            Mode = TerunFlow.Subscribe, Encoding = TerunEncoding.JSON)]
        private int _privateProtectedProperty;

        [Terun(""/phase184/conditional/current-private-method"", OnlyIf = nameof(CurrentPrivateMethod),
            Mode = TerunFlow.Subscribe, Encoding = TerunEncoding.JSON)]
        private int _currentPrivateMethod;
    }
}";
            var result = RunGenerator(source);

            Assert.DoesNotContain(
                result.Diagnostics,
                diagnostic => diagnostic.Id == "TERUN015" || diagnostic.Id == "TERUN016");
            var generated = result.GeneratedTrees
                .Select(tree => tree.GetText().ToString())
                .Single(text => text.Contains("partial class ConditionalState", StringComparison.Ordinal));
            Assert.Contains("ProtectedProperty", generated, StringComparison.Ordinal);
            Assert.Contains("ProtectedInternalMethod()", generated, StringComparison.Ordinal);
            Assert.Contains("PrivateProtectedProperty", generated, StringComparison.Ordinal);
            Assert.Contains("CurrentPrivateMethod()", generated, StringComparison.Ordinal);
            Assert.DoesNotContain(
                RunGeneratorAndUpdateCompilation(source).GetDiagnostics(),
                diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        }

        [Fact]
        public void RoslynAndReflectionRejectPrivateBaseOnlyIf()
        {
            var roslyn = RunGenerator(@"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    public class ConditionalBase
    {
        private bool Hidden => true;
    }

    public partial class ConditionalState : ConditionalBase
    {
        [Terun(""/phase184/conditional/private-base"", OnlyIf = ""Hidden"")]
        private int _value;
    }
}");
            var reflection = ScanReflectionConditionKinds(typeof(ReflectionInheritedConditionFixture));

            Assert.Contains(roslyn.Diagnostics, diagnostic => diagnostic.Id == "TERUN015");
            Assert.Equal(
                TerunConditionMemberKind.Missing,
                reflection[nameof(ReflectionInheritedConditionFixture.PrivateBase)]);
        }

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
        [Fact]
        public void GeneratedBarePublisherObserverSideChannelCompilesWithoutCaptureSequenceState()
        {
            var output = RunGeneratorAndUpdateCompilation(@"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace UnityEngine.Scripting
{
    [System.AttributeUsage(System.AttributeTargets.All)]
    public sealed class PreserveAttribute : System.Attribute { }
}

namespace Demo
{
    public partial class BarePublisher
    {
        [Terun(""/phase184/bare-observer"")]
        private float _value;
    }
}");

            Assert.DoesNotContain(
                output.GetDiagnostics(),
                diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        }
#endif

        [Fact]
        public void ReflectionScannerMatchesAccessibleInheritedOnlyIfShapes()
        {
            var members = ScanReflectionConditionKinds(typeof(ReflectionInheritedConditionFixture));

            Assert.Equal(
                TerunConditionMemberKind.Field,
                members[nameof(ReflectionInheritedConditionFixture.PublicFieldProbe)]);
            Assert.Equal(
                TerunConditionMemberKind.Property,
                members[nameof(ReflectionInheritedConditionFixture.ProtectedPropertyProbe)]);
            Assert.Equal(
                TerunConditionMemberKind.Method,
                members[nameof(ReflectionInheritedConditionFixture.ProtectedInternalMethodProbe)]);
            Assert.Equal(
                TerunConditionMemberKind.Field,
                members[nameof(ReflectionInheritedConditionFixture.InternalFieldProbe)]);
            Assert.Equal(
                TerunConditionMemberKind.Property,
                members[nameof(ReflectionInheritedConditionFixture.PrivateProtectedPropertyProbe)]);
            Assert.Equal(
                TerunConditionMemberKind.Method,
                members[nameof(ReflectionInheritedConditionFixture.CurrentPrivateMethodProbe)]);
        }

        [Fact]
        public void RoslynAndReflectionDoNotBypassInvalidInheritedOnlyIfShadow()
        {
            var roslyn = RunGenerator(@"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    public class ConditionalGrandBase
    {
        protected bool Gate => true;
    }

    public class ConditionalBase : ConditionalGrandBase
    {
        public new int Gate;
    }

    public partial class ConditionalState : ConditionalBase
    {
        [Terun(""/phase184/conditional/invalid-shadow"", OnlyIf = ""Gate"")]
        private int _value;
    }
}");
            var reflection = ScanReflectionConditionKinds(typeof(ReflectionInheritedConditionFixture));

            Assert.Contains(roslyn.Diagnostics, diagnostic => diagnostic.Id == "TERUN016");
            Assert.DoesNotContain(roslyn.Diagnostics, diagnostic => diagnostic.Id == "TERUN015");
            Assert.Equal(
                TerunConditionMemberKind.Invalid,
                reflection[nameof(ReflectionInheritedConditionFixture.InvalidShadowProbe)]);
        }

        [Fact]
        public void RoslynGeneratorRejectsExplicitEmptyOnlyIf()
        {
            var result = RunGenerator(@"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    public partial class ConditionalState
    {
        [Terun(""/phase184/conditional"", OnlyIf = """")]
        private int _count;
    }
}");

            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == "TERUN015");
        }

        [Fact]
        public void RoslynAndReflectionRejectWhitespacePaddedOnlyIf()
        {
            var roslyn = RunGenerator(@"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    public partial class ConditionalState
    {
        private bool Enabled => true;

        [Terun(""/phase184/conditional"", OnlyIf = "" Enabled "")]
        private int _count;
    }
}");
            var snapshot = ReadReflectionAttributeSnapshot(
                typeof(ReflectionArgumentsFixture).GetField(
                    nameof(ReflectionArgumentsFixture.WhitespaceCondition)));
            var onlyIf = ReadField<string>(snapshot, "OnlyIf");
            var presence = (TerunNamedArgumentPresence)ReadInt64Field(
                snapshot,
                "NamedArgumentPresence");
            var reflection = TerunReflectionGenerationModelLowerer.Lower(
                new[]
                {
                    new TerunReflectionGenerationMember(
                        "Demo", "ReflectionArgumentsFixture", "WhitespaceCondition",
                        "field", "System.Single", "float",
                        true, false, "", "/phase184/reflection/whitespace-condition",
                        "", -1f, 1, 0f, 0, "",
                        onlyIf: onlyIf,
                        namedArgumentPresence: presence,
                        conditionMemberKind: TerunConditionMemberKind.Missing)
                });

            Assert.Contains(roslyn.Diagnostics, diagnostic => diagnostic.Id == "TERUN015");
            Assert.Equal(" Enabled ", onlyIf);
            Assert.Contains(
                TerunGenerationModelValidator.Validate(reflection),
                diagnostic => diagnostic.Id == "TERUN015");
        }

    }
}
