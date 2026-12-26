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
        [Trait("Phase", "187-R4-C4")]
        public void RoslynGeneratorDoesNotInspectOrdinaryAttributedMembersAsTerunHosts()
        {
            var result = RunGenerator(@"
using System;

namespace Phase187R4C4
{
    public class Outer
    {
        public class Inner
        {
            [Obsolete]
            public int Value;
        }
    }
}");

            Assert.DoesNotContain(
                result.Diagnostics,
                diagnostic => diagnostic.Id == "TERUN623");
        }

        [Fact]
        [Trait("Phase", "187-R4-C4")]
        public void RoslynGeneratorPreservesHostIdentityReasonForTerunAndTerunService()
        {
            const string terunSource = @"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace Phase187R4C4
{
    public partial class Outer
    {
        public partial class Inner
        {
            [Terun(""/phase187/r4/c4/reason-run"")]
            private int _value;
        }
    }
}";
            var terun = RunGenerator(terunSource);
            var terunDiagnostic = Assert.Single(
                terun.Diagnostics.Where(
                    diagnostic => diagnostic.Id == "TERUN623"));
            Assert.Contains(
                "nested",
                terunDiagnostic.GetMessage(),
                StringComparison.OrdinalIgnoreCase);

            var terunService = RunGenerator(@"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace Phase187R4C4
{
    public class Outer
    {
        public partial class Inner
        {
            [TerunService(""/phase187/r4/c4/reason-service"", Type = ""Phase187R4C4.Service"", RequestSchemaName = ""Phase187R4C4.Request"", ResponseSchemaName = ""Phase187R4C4.Response"")]
            private void Invoke() { }
        }
    }
}");
            var serviceDiagnostic = Assert.Single(
                terunService.Diagnostics.Where(
                    diagnostic => diagnostic.Id == "TERUNSERVICE010"));
            Assert.Contains(
                "nested",
                serviceDiagnostic.GetMessage(),
                StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        [Trait("Phase", "187-R4-C4")]
        public void RoslynGeneratorRejectsUnsupportedTerunServiceHostTypeShapesWithReason()
        {
            var cases = new[]
            {
                ("record", @"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace Phase187R4C4
{
    public partial record RecordServiceHost
    {
        [TerunService(""/phase187/r4/c4/service-record"", Type = ""Phase187R4C4.ServiceRecord"", RequestSchemaName = ""Phase187R4C4.RequestRecord"", ResponseSchemaName = ""Phase187R4C4.ResponseRecord"")]
        private void Invoke() { }
    }
}"),
                ("struct", @"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace Phase187R4C4
{
    public partial struct StructServiceHost
    {
        [TerunService(""/phase187/r4/c4/service-struct"", Type = ""Phase187R4C4.ServiceStruct"", RequestSchemaName = ""Phase187R4C4.RequestStruct"", ResponseSchemaName = ""Phase187R4C4.ResponseStruct"")]
        private void Invoke() { }
    }
}"),
                ("interface", @"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace Phase187R4C4
{
    public partial interface InterfaceServiceHost
    {
        [TerunService(""/phase187/r4/c4/service-interface"", Type = ""Phase187R4C4.ServiceInterface"", RequestSchemaName = ""Phase187R4C4.RequestInterface"", ResponseSchemaName = ""Phase187R4C4.ResponseInterface"")]
        void Invoke();
    }
}")
            };

            foreach (var testCase in cases)
            {
                var result = RunGenerator(testCase.Item2);
                var diagnostic = Assert.Single(
                    result.Diagnostics.Where(
                        candidate => candidate.Id == "TERUNSERVICE010"));
                Assert.Contains(
                    testCase.Item1,
                    diagnostic.GetMessage(),
                    StringComparison.OrdinalIgnoreCase);
            }
        }

        [Fact]
        [Trait("Phase", "187-R4-C4")]
        public void RoslynGeneratorTreatsCaseOnlyTerunAndTerunServiceHintsAsCollisions()
        {
            var terun = RunGenerator(@"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace Phase187R4C4
{
    public partial class CaseHost
    {
        [Terun(""/phase187/r4/c4/case-run-one"")]
        private int _one;
    }

    public partial class casehost
    {
        [Terun(""/phase187/r4/c4/case-run-two"")]
        private int _two;
    }
}");
            var terunDiagnostics = terun.Diagnostics
                .Where(diagnostic => diagnostic.Id == "TERUN623")
                .ToArray();
            Assert.Equal(2, terunDiagnostics.Length);
            Assert.All(
                terunDiagnostics,
                diagnostic => Assert.Contains(
                    "CaseHost",
                    diagnostic.GetMessage(),
                    StringComparison.OrdinalIgnoreCase));

            var terunService = RunGenerator(@"
using Terun;
using Unity.FoxgloveSDK.Components;
namespace Phase187R4C4
{
    public partial class CaseServiceHost
    {
        [TerunService(""/phase187/r4/c4/case-service-one"", Type = ""Phase187R4C4.ServiceOne"", RequestSchemaName = ""Phase187R4C4.RequestOne"", ResponseSchemaName = ""Phase187R4C4.ResponseOne"")]
        private void InvokeOne() { }
    }

    public partial class caseservicehost
    {
        [TerunService(""/phase187/r4/c4/case-service-two"", Type = ""Phase187R4C4.ServiceTwo"", RequestSchemaName = ""Phase187R4C4.RequestTwo"", ResponseSchemaName = ""Phase187R4C4.ResponseTwo"")]
        private void InvokeTwo() { }
    }
}");
            var terunServiceDiagnostics = terunService.Diagnostics
                .Where(diagnostic => diagnostic.Id == "TERUNSERVICE010")
                .ToArray();
            Assert.Equal(2, terunServiceDiagnostics.Length);
            Assert.All(
                terunServiceDiagnostics,
                diagnostic => Assert.Contains(
                    "generated service source hint",
                    diagnostic.GetMessage(),
                    StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(
                terunService.Diagnostics,
                diagnostic => diagnostic.Id == "CS8785");
        }

        [Fact]
        [Trait("Phase", "187-R4-C4")]
        public void RoslynGeneratorReportsBothOwnersAndHintInCollisionDiagnostics()
        {
            var result = RunGenerator(@"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace A.B
{
    public partial class C
    {
        [Terun(""/phase187/r4/c4/collision-one"")]
        private int _value;
    }
}

namespace A
{
    public partial class B_C
    {
        [Terun(""/phase187/r4/c4/collision-two"")]
        private int _value;
    }
}");

            var diagnostics = result.Diagnostics
                .Where(diagnostic => diagnostic.Id == "TERUN623")
                .ToArray();
            Assert.Equal(2, diagnostics.Length);
            Assert.All(
                diagnostics,
                diagnostic => Assert.Contains(
                    "generated source hint",
                    diagnostic.GetMessage(),
                    StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        [Trait("Phase", "187-R4-C4")]
        public void ReflectionPreservesUserTypesNamedLikeCSharpAliases()
        {
            foreach (var alias in new[] { "int", "dynamic", "nint", "nuint", "string" })
            {
                var type = DefineDynamicGlobalType(alias);

                Assert.False(type.IsPrimitive);
                Assert.Equal(
                    "@" + alias,
                    TerunEmissionTypeNameFormatter.FromReflectionType(type));

                var shape = TerunReflectionTypeShapeBuilder.Build(type);
                Assert.Equal(TerunTypeShapeKind.Object, shape.Kind);
                Assert.Equal("@" + alias, shape.TypeName);
            }
        }

        private static Type DefineDynamicGlobalType(string name)
        {
            var assembly = AssemblyBuilder.DefineDynamicAssembly(
                new AssemblyName("Phase187R4C4Alias" + Guid.NewGuid().ToString("N")),
                AssemblyBuilderAccess.Run);
            var module = assembly.DefineDynamicModule("Main");
            return module.DefineType(
                    name,
                    TypeAttributes.Public | TypeAttributes.Class)
                .CreateType();
        }

        [Fact]
        public void RoslynGeneratorRejectsReadonlyNestedProtobufDtoInput()
        {
            var result = RunGenerator(@"
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Demo
{
    public sealed class Command
    {
        public int Value { get; }
    }

    public partial class CommandInput
    {
        [Terun(""/phase175/readonly_dto"", Mode = TerunFlow.Subscribe, Encoding = TerunEncoding.Protobuf)]
        private Command _incomingCommand;
    }
}");

            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == "TERUN200");
        }

        [Fact]
        [Trait("Phase", "187-R2-E01-002")]
        public void ReadonlyResponseFieldsStillValidateUnsupportedTypesInBothHosts()
        {
            var reflection = TerunServiceDtoReflectionValidator.Validate(
                typeof(E01ReadonlyResponse),
                TerunServiceDtoSide.Response,
                "/phase187/e01/readonly-response");
            Assert.Contains(reflection, diagnostic => diagnostic.Id == "TERUNSERVICE004"
                                                       && diagnostic.Path == "Response.Handle");
            Assert.Contains(reflection, diagnostic => diagnostic.Id == "TERUNSERVICE004"
                                                       && diagnostic.Path == "Response.ReadonlyProperty");

            var result = RunGenerator(@"
using System;
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Phase187E01
{
    public sealed class Response
    {
        public readonly IntPtr Handle;
        public IntPtr ReadonlyProperty { get { return IntPtr.Zero; } }
    }

    public partial class Host
    {
        [TerunService(""/phase187/e01/readonly-response"", Type = ""Phase187E01.Service"", RequestSchemaName = ""Phase187E01.Request"", ResponseSchemaName = ""Phase187E01.Response"")]
        private Response Invoke(int request) => new Response();
    }
}");

            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == "TERUNSERVICE004"
                                                               && diagnostic.GetMessage().Contains("Response.Handle", StringComparison.Ordinal));
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Id == "TERUNSERVICE004"
                                                               && diagnostic.GetMessage().Contains("Response.ReadonlyProperty", StringComparison.Ordinal));
        }

        [Fact]
        public void GeneratedProtobufDtoAndCollectionInputCompilesWithItsHostType()
        {
            var output = RunGeneratorAndUpdateCompilation(@"
using System.Collections.Generic;
using Terun;
using Unity.FoxgloveSDK.Components;

namespace UnityEngine.Scripting
{
    [System.AttributeUsage(System.AttributeTargets.All)]
    public sealed class PreserveAttribute : System.Attribute { }
}

namespace Demo
{
    public enum CommandKind { Unknown = 0, Start = 1 }

    public sealed class Command
    {
        public int Sequence { get; set; }
        public float Confidence { get; set; }
        public sbyte SignedByte { get; set; }
        public short SignedShort { get; set; }
        public byte UnsignedByte { get; set; }
        public ushort UnsignedShort { get; set; }
        public byte[] Bytes { get; set; }
        public List<short> Offsets { get; set; }
        public List<int> Values { get; set; }
        public List<CommandKind> Kinds { get; set; }
    }

    public partial class CommandInput
    {
        [Terun(""/phase175/commands"", Mode = TerunFlow.Subscribe, Encoding = TerunEncoding.Protobuf)]
        private Command _incomingCommand;

        [Terun(""/phase175/ints"", Mode = TerunFlow.Subscribe, Encoding = TerunEncoding.Protobuf)]
        private int[] _incomingInts;

        [Terun(""/phase175/bytes"", Mode = TerunFlow.Subscribe, Encoding = TerunEncoding.Protobuf)]
        private byte[] _incomingBytes;

        [Terun(""/phase175/shorts"", Mode = TerunFlow.Subscribe, Encoding = TerunEncoding.Protobuf)]
        private List<short> _incomingShorts;

        [Terun(""/phase175/byte"", Mode = TerunFlow.Subscribe, Encoding = TerunEncoding.Protobuf)]
        private byte _incomingByte;

        [Terun(""/phase175/kind"", Mode = TerunFlow.Subscribe, Encoding = TerunEncoding.Protobuf)]
        private CommandKind _incomingKind;
    }
}");

            Assert.DoesNotContain(
                output.GetDiagnostics(),
                diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        }

    }
}
