// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Native/Terun
// Purpose: Emits owned native ROS2 equality and dispose helpers.

using System;
using System.Globalization;
using System.Text;

namespace Unity.FoxgloveSDK.Editor
{
    internal static partial class Ros2OwnedCopyEmitter
    {
        internal static void EmitEqualsMethod(
            StringBuilder sb,
            string pad,
            string methodName,
            TerunRos2MessageShape shape,
            NestedHelperRegistry helpers)
        {
            var typeName = Ros2InputDispatchEmitter.GlobalTypeName(shape.FullyQualifiedTypeName);
            sb.AppendLine(pad + "    private static bool " + methodName + "(" + typeName + " left, " + typeName + " right)");
            sb.AppendLine(pad + "    {");
            sb.AppendLine(pad + "        if (global::System.Object.ReferenceEquals(left, right)) return true;");
            sb.AppendLine(pad + "        if (left == null || right == null) return false;");
            for (var memberIndex = 0; memberIndex < shape.Members.Count; memberIndex++)
                EmitEqualsMember(sb, pad + "        ", shape.Members[memberIndex], memberIndex, helpers);
            sb.AppendLine(pad + "        return true;");
            sb.AppendLine(pad + "    }");
        }

        private static void EmitEqualsMember(
            StringBuilder sb,
            string pad,
            TerunRos2MessageMemberShape member,
            int memberIndex,
            NestedHelperRegistry helpers)
        {
            var name = IdentifierUtils.EscapeIdentifier(member.Name);
            var left = "left." + name;
            var right = "right." + name;
            if (member.Kind == TerunRos2MessageMemberKind.NestedMessage)
            {
                var helper = helpers.Get(member.NestedShape);
                sb.AppendLine(pad + "if (!" + helper.EqualsName + "(" + left + ", " + right + ")) return false;");
                return;
            }

            if (member.Kind != TerunRos2MessageMemberKind.Sequence)
            {
                var valueType = Ros2InputDispatchEmitter.GlobalTypeName(member.FullyQualifiedTypeName);
                sb.AppendLine(pad + "if (!global::System.Collections.Generic.EqualityComparer<" + valueType + ">.Default.Equals(" + left + ", " + right + ")) return false;");
                return;
            }

            var suffix = memberIndex.ToString(CultureInfo.InvariantCulture);
            var leftSequence = "__leftSequence_" + suffix;
            var rightSequence = "__rightSequence_" + suffix;
            var leftCount = member.SequenceRepresentation == TerunRos2SequenceRepresentation.List
                ? leftSequence + ".Count"
                : leftSequence + ".Length";
            var rightCount = member.SequenceRepresentation == TerunRos2SequenceRepresentation.List
                ? rightSequence + ".Count"
                : rightSequence + ".Length";
            sb.AppendLine(pad + "var " + leftSequence + " = " + left + ";");
            sb.AppendLine(pad + "var " + rightSequence + " = " + right + ";");
            sb.AppendLine(pad + "if (!global::System.Object.ReferenceEquals(" + leftSequence + ", " + rightSequence + "))");
            sb.AppendLine(pad + "{");
            sb.AppendLine(pad + "    if (" + leftSequence + " == null || " + rightSequence + " == null) return false;");
            sb.AppendLine(pad + "    if (" + leftCount + " != " + rightCount + ") return false;");
            sb.AppendLine(pad + "    for (var __i = 0; __i < " + leftCount + "; __i++)");
            sb.AppendLine(pad + "    {");
            if (member.NestedShape != null)
            {
                var helper = helpers.Get(member.NestedShape);
                sb.AppendLine(pad + "        if (!" + helper.EqualsName + "(" + leftSequence + "[__i], " + rightSequence + "[__i])) return false;");
            }
            else
            {
                var elementType = Ros2InputDispatchEmitter.GlobalTypeName(member.SequenceElementTypeName);
                sb.AppendLine(pad + "        if (!global::System.Collections.Generic.EqualityComparer<" + elementType + ">.Default.Equals(" + leftSequence + "[__i], " + rightSequence + "[__i])) return false;");
            }
            sb.AppendLine(pad + "    }");
            sb.AppendLine(pad + "}");
        }

        internal static void EmitDisposeMethod(
            StringBuilder sb,
            string pad,
            string methodName,
            TerunRos2MessageShape shape,
            NestedHelperRegistry helpers)
        {
            var typeName = Ros2InputDispatchEmitter.GlobalTypeName(shape.FullyQualifiedTypeName);
            sb.AppendLine(pad + "    private static void " + methodName + "(" + typeName + " owned)");
            sb.AppendLine(pad + "    {");
            sb.AppendLine(pad + "        if (owned == null) return;");
            sb.AppendLine(pad + "        global::System.Runtime.ExceptionServices.ExceptionDispatchInfo __firstCleanupException = null;");
            foreach (var member in shape.Members)
                EmitDisposeMember(sb, pad + "        ", member, helpers);
            EmitCapturedCleanupCall(sb, pad + "        ", "owned.Dispose();");
            sb.AppendLine(pad + "        if (__firstCleanupException != null)");
            sb.AppendLine(pad + "            __firstCleanupException.Throw();");
            sb.AppendLine(pad + "    }");
        }

        private static void EmitDisposeMember(
            StringBuilder sb,
            string pad,
            TerunRos2MessageMemberShape member,
            NestedHelperRegistry helpers)
        {
            if (member.NestedShape == null)
                return;

            var name = IdentifierUtils.EscapeIdentifier(member.Name);
            var local = IdentifierUtils.SanitizeIdentifier(member.Name);
            var helper = helpers.Get(member.NestedShape);
            sb.AppendLine(pad + "var __owned_" + local + " = owned." + name + ";");
            if (member.Kind == TerunRos2MessageMemberKind.Sequence)
            {
                if (member.SequenceRepresentation == TerunRos2SequenceRepresentation.FixedArray && !member.CanWrite)
                {
                    sb.AppendLine(pad + "if (__owned_" + local + " != null)");
                    sb.AppendLine(pad + "    for (var __i = 0; __i < __owned_" + local + ".Length; __i++)");
                    sb.AppendLine(pad + "    {");
                    sb.AppendLine(pad + "        var __item = __owned_" + local + "[__i];");
                    sb.AppendLine(pad + "        var __detachedItem = false;");
                    sb.AppendLine(pad + "        try");
                    sb.AppendLine(pad + "        {");
                    sb.AppendLine(pad + "            __owned_" + local + "[__i] = null;");
                    sb.AppendLine(pad + "            __detachedItem = !global::System.Object.ReferenceEquals(__owned_" + local + "[__i], __item);");
                    sb.AppendLine(pad + "        }");
                    sb.AppendLine(pad + "        catch (global::System.Exception __cleanupException)");
                    sb.AppendLine(pad + "        {");
                    sb.AppendLine(pad + "            if (__firstCleanupException == null)");
                    sb.AppendLine(pad + "                __firstCleanupException = global::System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(__cleanupException);");
                    sb.AppendLine(pad + "            __detachedItem = !global::System.Object.ReferenceEquals(__owned_" + local + "[__i], __item);");
                    sb.AppendLine(pad + "        }");
                    sb.AppendLine(pad + "        if (__detachedItem)");
                    EmitCapturedCleanupCall(sb, pad + "            ", helper.DisposeName + "(__item);");
                    sb.AppendLine(pad + "    }");
                }
                else
                {
                    EmitOwnedMemberDetach(sb, pad, name, local);
                    sb.AppendLine(pad + "if (__detachedOwned_" + local + " && __owned_" + local + " != null)");
                    sb.AppendLine(pad + "    foreach (var __item in __owned_" + local + ")");
                    EmitCapturedCleanupCall(sb, pad + "        ", helper.DisposeName + "(__item);");
                }
            }
            else
            {
                EmitOwnedMemberDetach(sb, pad, name, local);
                sb.AppendLine(pad + "if (__detachedOwned_" + local + ")");
                EmitCapturedCleanupCall(sb, pad + "    ", helper.DisposeName + "(__owned_" + local + ");");
            }
        }

        private static void EmitOwnedMemberDetach(StringBuilder sb, string pad, string name, string local)
        {
            sb.AppendLine(pad + "var __detachedOwned_" + local + " = false;");
            sb.AppendLine(pad + "try");
            sb.AppendLine(pad + "{");
            sb.AppendLine(pad + "    owned." + name + " = null;");
            sb.AppendLine(pad + "    __detachedOwned_" + local + " = !global::System.Object.ReferenceEquals(owned." + name + ", __owned_" + local + ");");
            sb.AppendLine(pad + "}");
            sb.AppendLine(pad + "catch (global::System.Exception __cleanupException)");
            sb.AppendLine(pad + "{");
            sb.AppendLine(pad + "    if (__firstCleanupException == null)");
            sb.AppendLine(pad + "        __firstCleanupException = global::System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(__cleanupException);");
            sb.AppendLine(pad + "    __detachedOwned_" + local + " = !global::System.Object.ReferenceEquals(owned." + name + ", __owned_" + local + ");");
            sb.AppendLine(pad + "}");
        }

        private static void EmitCapturedCleanupCall(StringBuilder sb, string pad, string call)
        {
            sb.AppendLine(pad + "try");
            sb.AppendLine(pad + "{");
            sb.AppendLine(pad + "    " + call);
            sb.AppendLine(pad + "}");
            sb.AppendLine(pad + "catch (global::System.Exception __cleanupException)");
            sb.AppendLine(pad + "{");
            sb.AppendLine(pad + "    if (__firstCleanupException == null)");
            sb.AppendLine(pad + "        __firstCleanupException = global::System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(__cleanupException);");
            sb.AppendLine(pad + "}");
        }
    }
}
