// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Native/Terun
// Purpose: Emits owned native ROS2 deep-copy helpers and nested helper registry.

using System;
using System.Collections.Generic;
using System.Text;

namespace Unity.FoxgloveSDK.Editor
{
    internal static partial class Ros2OwnedCopyEmitter
    {
        internal static void EmitCopyMethod(
            StringBuilder sb,
            string pad,
            string copyName,
            string disposeName,
            TerunRos2MessageShape shape,
            NestedHelperRegistry helpers)
        {
            var typeName = Ros2InputDispatchEmitter.GlobalTypeName(shape.FullyQualifiedTypeName);
            sb.AppendLine(pad + "    private static " + typeName + " " + copyName + "(");
            sb.AppendLine(pad + "        " + typeName + " source,");
            sb.AppendLine(pad + "        " + Ros2InputDispatchEmitter.NativeNamespace + "TerunRos2CopyContext budget)");
            sb.AppendLine(pad + "    {");
            sb.AppendLine(pad + "        if (source == null) return null;");
            sb.AppendLine(pad + "        if (budget == null) throw new global::System.ArgumentNullException(nameof(budget));");
            sb.AppendLine(pad + "        var target = new " + typeName + "();");
            sb.AppendLine(pad + "        try");
            sb.AppendLine(pad + "        {");
            foreach (var member in shape.Members)
                EmitCopyMember(sb, pad + "            ", member, helpers);
            sb.AppendLine(pad + "            return target;");
            sb.AppendLine(pad + "        }");
            sb.AppendLine(pad + "        catch");
            sb.AppendLine(pad + "        {");
            EmitBestEffortDisposeCall(sb, pad + "            ", disposeName + "(target);");
            sb.AppendLine(pad + "            throw;");
            sb.AppendLine(pad + "        }");
            sb.AppendLine(pad + "    }");
        }

        private static void EmitCopyMember(
            StringBuilder sb,
            string pad,
            TerunRos2MessageMemberShape member,
            NestedHelperRegistry helpers)
        {
            var name = IdentifierUtils.EscapeIdentifier(member.Name);
            var source = "source." + name;
            var target = "target." + name;
            var local = IdentifierUtils.SanitizeIdentifier(member.Name);
            switch (member.Kind)
            {
                case TerunRos2MessageMemberKind.Scalar:
                case TerunRos2MessageMemberKind.Enum:
                    sb.AppendLine(pad + target + " = " + source + ";");
                    return;
                case TerunRos2MessageMemberKind.String:
                    sb.AppendLine(pad + "var __source_" + local + " = " + source + ";");
                    sb.AppendLine(pad + "if (__source_" + local + " != null)");
                    sb.AppendLine(pad + "    budget.RequireBytes(checked((long)__source_" + local + ".Length * 2L));");
                    sb.AppendLine(pad + target + " = __source_" + local + ";");
                    return;
                case TerunRos2MessageMemberKind.NestedMessage:
                    EmitNestedCopyMember(sb, pad, member, source, target, local, helpers);
                    return;
                case TerunRos2MessageMemberKind.Sequence:
                    EmitSequenceCopyMember(sb, pad, member, source, target, local, helpers);
                    return;
                default:
                    throw new InvalidOperationException("Unsupported ROS2 copy member kind: " + member.Kind + ".");
            }
        }

        private static void EmitNestedCopyMember(
            StringBuilder sb,
            string pad,
            TerunRos2MessageMemberShape member,
            string source,
            string target,
            string local,
            NestedHelperRegistry helpers)
        {
            var helper = helpers.Get(member.NestedShape);
            sb.AppendLine(pad + "var __defaultOwned_" + local + " = " + target + ";");
            sb.AppendLine(pad + "var __detachedDefault_" + local + " = false;");
            sb.AppendLine(pad + "try");
            sb.AppendLine(pad + "{");
            sb.AppendLine(pad + "    " + target + " = null;");
            sb.AppendLine(pad + "    __detachedDefault_" + local + " = !global::System.Object.ReferenceEquals(" + target + ", __defaultOwned_" + local + ");");
            sb.AppendLine(pad + "}");
            sb.AppendLine(pad + "catch");
            sb.AppendLine(pad + "{");
            sb.AppendLine(pad + "    __detachedDefault_" + local + " = !global::System.Object.ReferenceEquals(" + target + ", __defaultOwned_" + local + ");");
            sb.AppendLine(pad + "    if (__detachedDefault_" + local + ")");
            EmitBestEffortDisposeCall(sb, pad + "        ", helper.DisposeName + "(__defaultOwned_" + local + ");");
            sb.AppendLine(pad + "    throw;");
            sb.AppendLine(pad + "}");
            sb.AppendLine(pad + "if (__detachedDefault_" + local + ")");
            sb.AppendLine(pad + "    " + helper.DisposeName + "(__defaultOwned_" + local + ");");
            sb.AppendLine(pad + "var __copied_" + local + " = " + helper.CopyName + "(" + source + ", budget);");
            sb.AppendLine(pad + "try");
            sb.AppendLine(pad + "{");
            sb.AppendLine(pad + "    " + target + " = __copied_" + local + ";");
            sb.AppendLine(pad + "}");
            sb.AppendLine(pad + "catch");
            sb.AppendLine(pad + "{");
            sb.AppendLine(pad + "    if (global::System.Object.ReferenceEquals(" + target + ", __copied_" + local + "))");
            sb.AppendLine(pad + "    {");
            sb.AppendLine(pad + "        try");
            sb.AppendLine(pad + "        {");
            sb.AppendLine(pad + "            " + target + " = null;");
            sb.AppendLine(pad + "        }");
            sb.AppendLine(pad + "        catch");
            sb.AppendLine(pad + "        {");
            sb.AppendLine(pad + "        }");
            sb.AppendLine(pad + "    }");
            sb.AppendLine(pad + "    if (!global::System.Object.ReferenceEquals(" + target + ", __copied_" + local + "))");
            EmitBestEffortDisposeCall(sb, pad + "        ", helper.DisposeName + "(__copied_" + local + ");");
            sb.AppendLine(pad + "    throw;");
            sb.AppendLine(pad + "}");
        }

        private static void EmitSequenceCopyMember(
            StringBuilder sb,
            string pad,
            TerunRos2MessageMemberShape member,
            string source,
            string target,
            string local,
            NestedHelperRegistry helpers)
        {
            var elementType = Ros2InputDispatchEmitter.GlobalTypeName(member.SequenceElementTypeName);
            sb.AppendLine(pad + "var __source_" + local + " = " + source + ";");
            var detachesWritableDefault = member.NestedShape != null
                                          && member.CanWrite
                                          && member.SequenceRepresentation != TerunRos2SequenceRepresentation.FixedArray;
            if (detachesWritableDefault)
            {
                var helper = helpers.Get(member.NestedShape);
                sb.AppendLine(pad + "var __defaultOwned_" + local + " = " + target + ";");
                sb.AppendLine(pad + "var __detachedDefault_" + local + " = false;");
                sb.AppendLine(pad + "try");
                sb.AppendLine(pad + "{");
                sb.AppendLine(pad + "    " + target + " = null;");
                sb.AppendLine(pad + "    __detachedDefault_" + local + " = !global::System.Object.ReferenceEquals(" + target + ", __defaultOwned_" + local + ");");
                sb.AppendLine(pad + "}");
                sb.AppendLine(pad + "catch");
                sb.AppendLine(pad + "{");
                sb.AppendLine(pad + "    __detachedDefault_" + local + " = !global::System.Object.ReferenceEquals(" + target + ", __defaultOwned_" + local + ");");
                sb.AppendLine(pad + "    if (__detachedDefault_" + local + " && __defaultOwned_" + local + " != null)");
                sb.AppendLine(pad + "        foreach (var __owned in __defaultOwned_" + local + ")");
                EmitBestEffortDisposeCall(sb, pad + "            ", helper.DisposeName + "(__owned);");
                sb.AppendLine(pad + "    throw;");
                sb.AppendLine(pad + "}");
                sb.AppendLine(pad + "if (__detachedDefault_" + local + " && __defaultOwned_" + local + " != null)");
                sb.AppendLine(pad + "    foreach (var __owned in __defaultOwned_" + local + ")");
                sb.AppendLine(pad + "        " + helper.DisposeName + "(__owned);");
            }
            if (member.SequenceRepresentation == TerunRos2SequenceRepresentation.FixedArray)
            {
                sb.AppendLine(pad + "if (__source_" + local + " == null)");
                sb.AppendLine(pad + "    throw new global::System.InvalidOperationException(\"Fixed ROS2 sequence source must not be null.\");");
                sb.AppendLine(pad + "var __target_" + local + " = " + target + ";");
                var sourceLength = "sourceLength_" + local;
                var targetLength = "targetLength_" + local;
                sb.AppendLine(pad + "var " + sourceLength + " = __source_" + local + ".Length;");
                sb.AppendLine(pad + "var " + targetLength + " = __target_" + local + " == null ? -1 : __target_" + local + ".Length;");
                var expected = member.FixedSize > 0 ? member.FixedSize.ToString() : sourceLength;
                sb.AppendLine(pad + "if (" + targetLength + " != " + expected + " || " + sourceLength + " != " + targetLength + ")");
                sb.AppendLine(pad + "    throw new global::System.InvalidOperationException(\"Fixed ROS2 sequence target length does not match sourceLength/targetLength.\");");
                EmitBudget(sb, pad, sourceLength, member.SequenceElementTypeName);
                sb.AppendLine(pad + "for (var __i = 0; __i < " + sourceLength + "; __i++)");
                sb.AppendLine(pad + "{");
                EmitSequenceElementAssignment(sb, pad + "    ", member, "__target_" + local + "[__i]", "__source_" + local + "[__i]", helpers);
                sb.AppendLine(pad + "}");
                return;
            }

            sb.AppendLine(pad + "if (__source_" + local + " == null)");
            sb.AppendLine(pad + "{");
            if (!detachesWritableDefault)
                sb.AppendLine(pad + "    " + target + " = null;");
            sb.AppendLine(pad + "}");
            sb.AppendLine(pad + "else");
            sb.AppendLine(pad + "{");
            var count = member.SequenceRepresentation == TerunRos2SequenceRepresentation.List
                ? "__source_" + local + ".Count"
                : "__source_" + local + ".Length";
            EmitBudget(sb, pad + "    ", count, member.SequenceElementTypeName);
            var storageType = member.SequenceRepresentation == TerunRos2SequenceRepresentation.List
                ? "global::System.Collections.Generic.List<" + elementType + ">"
                : elementType + "[]";
            var allocation = member.SequenceRepresentation == TerunRos2SequenceRepresentation.List
                ? "new " + storageType + "(" + count + ")"
                : "new " + elementType + "[" + count + "]";
            sb.AppendLine(pad + "    var __values_" + local + " = " + allocation + ";");
            sb.AppendLine(pad + "    try");
            sb.AppendLine(pad + "    {");
            sb.AppendLine(pad + "        for (var __i = 0; __i < " + count + "; __i++)");
            sb.AppendLine(pad + "        {");
            if (member.SequenceRepresentation == TerunRos2SequenceRepresentation.List)
                EmitSequenceElementAdd(sb, pad + "            ", member, "__values_" + local, "__source_" + local + "[__i]", helpers);
            else
                EmitSequenceElementAssignment(sb, pad + "            ", member, "__values_" + local + "[__i]", "__source_" + local + "[__i]", helpers);
            sb.AppendLine(pad + "        }");
            sb.AppendLine(pad + "        " + target + " = __values_" + local + ";");
            sb.AppendLine(pad + "    }");
            sb.AppendLine(pad + "    catch");
            sb.AppendLine(pad + "    {");
            if (member.NestedShape != null)
            {
                var helper = helpers.Get(member.NestedShape);
                sb.AppendLine(pad + "        if (global::System.Object.ReferenceEquals(" + target + ", __values_" + local + "))");
                sb.AppendLine(pad + "        {");
                sb.AppendLine(pad + "            try");
                sb.AppendLine(pad + "            {");
                sb.AppendLine(pad + "                " + target + " = null;");
                sb.AppendLine(pad + "            }");
                sb.AppendLine(pad + "            catch");
                sb.AppendLine(pad + "            {");
                sb.AppendLine(pad + "            }");
                sb.AppendLine(pad + "        }");
                sb.AppendLine(pad + "        if (!global::System.Object.ReferenceEquals(" + target + ", __values_" + local + "))");
                sb.AppendLine(pad + "            foreach (var __owned in __values_" + local + ")");
                EmitBestEffortDisposeCall(sb, pad + "                ", helper.DisposeName + "(__owned);");
            }
            sb.AppendLine(pad + "        throw;");
            sb.AppendLine(pad + "    }");
            sb.AppendLine(pad + "}");
        }

        private static void EmitSequenceElementAssignment(
            StringBuilder sb,
            string pad,
            TerunRos2MessageMemberShape member,
            string destination,
            string source,
            NestedHelperRegistry helpers)
        {
            if (member.NestedShape != null)
            {
                var helper = helpers.Get(member.NestedShape);
                if (member.SequenceRepresentation == TerunRos2SequenceRepresentation.FixedArray)
                {
                    sb.AppendLine(pad + "var __copiedItem = " + helper.CopyName + "(" + source + ", budget);");
                    sb.AppendLine(pad + "try");
                    sb.AppendLine(pad + "{");
                    sb.AppendLine(pad + "    var __defaultItem = " + destination + ";");
                    sb.AppendLine(pad + "    " + destination + " = null;");
                    sb.AppendLine(pad + "    " + helper.DisposeName + "(__defaultItem);");
                    sb.AppendLine(pad + "    " + destination + " = __copiedItem;");
                    sb.AppendLine(pad + "}");
                    sb.AppendLine(pad + "catch");
                    sb.AppendLine(pad + "{");
                    EmitBestEffortDisposeCall(sb, pad + "    ", helper.DisposeName + "(__copiedItem);");
                    sb.AppendLine(pad + "    throw;");
                    sb.AppendLine(pad + "}");
                }
                else
                {
                    sb.AppendLine(pad + destination + " = " + helper.CopyName + "(" + source + ", budget);");
                }
            }
            else if (string.Equals(member.SequenceElementTypeName, "System.String", StringComparison.Ordinal))
            {
                sb.AppendLine(pad + "var __item = " + source + ";");
                sb.AppendLine(pad + "if (__item != null) budget.RequireBytes(checked((long)__item.Length * 2L));");
                sb.AppendLine(pad + destination + " = __item;");
            }
            else
            {
                sb.AppendLine(pad + destination + " = " + source + ";");
            }
        }

        private static void EmitSequenceElementAdd(
            StringBuilder sb,
            string pad,
            TerunRos2MessageMemberShape member,
            string destination,
            string source,
            NestedHelperRegistry helpers)
        {
            if (member.NestedShape != null)
            {
                var helper = helpers.Get(member.NestedShape);
                sb.AppendLine(pad + "var __copiedItem = " + helper.CopyName + "(" + source + ", budget);");
                sb.AppendLine(pad + "try");
                sb.AppendLine(pad + "{");
                sb.AppendLine(pad + "    " + destination + ".Add(__copiedItem);");
                sb.AppendLine(pad + "}");
                sb.AppendLine(pad + "catch");
                sb.AppendLine(pad + "{");
                sb.AppendLine(pad + "    try");
                sb.AppendLine(pad + "    {");
                sb.AppendLine(pad + "        " + helper.DisposeName + "(__copiedItem);");
                sb.AppendLine(pad + "    }");
                sb.AppendLine(pad + "    catch");
                sb.AppendLine(pad + "    {");
                sb.AppendLine(pad + "    }");
                sb.AppendLine(pad + "    throw;");
                sb.AppendLine(pad + "}");
            }
            else if (string.Equals(member.SequenceElementTypeName, "System.String", StringComparison.Ordinal))
            {
                sb.AppendLine(pad + "var __item = " + source + ";");
                sb.AppendLine(pad + "if (__item != null) budget.RequireBytes(checked((long)__item.Length * 2L));");
                sb.AppendLine(pad + destination + ".Add(__item);");
            }
            else
            {
                sb.AppendLine(pad + destination + ".Add(" + source + ");");
            }
        }

        private static void EmitBudget(StringBuilder sb, string pad, string count, string elementType)
        {
            sb.AppendLine(
                pad
                + "budget.RequireSequenceElements(checked((long)"
                + count
                + "), "
                + ElementSize(elementType)
                + ");");
        }

        private static void EmitBestEffortDisposeCall(StringBuilder sb, string pad, string call)
        {
            sb.AppendLine(pad + "try");
            sb.AppendLine(pad + "{");
            sb.AppendLine(pad + "    " + call);
            sb.AppendLine(pad + "}");
            sb.AppendLine(pad + "catch");
            sb.AppendLine(pad + "{");
            sb.AppendLine(pad + "}");
        }

        private static int ElementSize(string typeName)
        {
            switch (typeName)
            {
                case "System.Boolean": case "System.Byte": case "System.SByte": return 1;
                case "System.Int16": case "System.UInt16": case "System.Char": return 2;
                case "System.Int32": case "System.UInt32": case "System.Single": return 4;
                case "System.Int64": case "System.UInt64": case "System.Double": return 8;
                case "System.String": return 8;
                default: return 8;
            }
        }

        internal sealed class NestedHelperRegistry
        {
            private readonly int rootIndex;
            private readonly List<NestedHelper> helpers = new List<NestedHelper>();
            private readonly Dictionary<string, NestedHelper> byIdentity =
                new Dictionary<string, NestedHelper>(StringComparer.Ordinal);

            public NestedHelperRegistry(int rootIndex) => this.rootIndex = rootIndex;

            public int Count => helpers.Count;
            public NestedHelper this[int index] => helpers[index];

            public NestedHelper Get(TerunRos2MessageShape shape)
            {
                if (shape == null)
                    throw new InvalidOperationException("Nested ROS2 member is missing its recursive copy shape.");
                var identity = shape.CopyShapeIdentity + "|" + shape.FullyQualifiedTypeName;
                if (byIdentity.TryGetValue(identity, out var existing))
                    return existing;
                var index = helpers.Count;
                var helper = new NestedHelper(
                    shape,
                    "__TerunRos2CopyNested_" + rootIndex + "_" + index,
                    "__TerunRos2DisposeNested_" + rootIndex + "_" + index,
                    "__TerunRos2EqualsNested_" + rootIndex + "_" + index);
                helpers.Add(helper);
                byIdentity.Add(identity, helper);
                return helper;
            }
        }

        internal sealed class NestedHelper
        {
            public NestedHelper(
                TerunRos2MessageShape shape,
                string copyName,
                string disposeName,
                string equalsName)
            {
                Shape = shape;
                CopyName = copyName;
                DisposeName = disposeName;
                EqualsName = equalsName;
            }

            public TerunRos2MessageShape Shape { get; }
            public string CopyName { get; }
            public string DisposeName { get; }
            public string EqualsName { get; }
        }
    }
}
