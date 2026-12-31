// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: Allocation-bounded primitive Protobuf wire helpers used by generated Terun code.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>Primitive wire writer used by generated Terun Protobuf publishers.</summary>
    public static class TerunProtobufWire
    {
        public static void WriteBool(List<byte> buffer, int fieldNumber, bool value)
        {
            if (value)
                WriteVarintField(buffer, fieldNumber, 1UL);
        }

        public static void WriteInt32(List<byte> buffer, int fieldNumber, int value)
        {
            if (value != 0)
                WriteVarintField(buffer, fieldNumber, unchecked((ulong)(long)value));
        }

        public static void WriteUInt32(List<byte> buffer, int fieldNumber, uint value)
        {
            if (value != 0)
                WriteVarintField(buffer, fieldNumber, value);
        }

        public static void WriteInt64(List<byte> buffer, int fieldNumber, long value)
        {
            if (value != 0)
                WriteVarintField(buffer, fieldNumber, unchecked((ulong)value));
        }

        public static void WriteUInt64(List<byte> buffer, int fieldNumber, ulong value)
        {
            if (value != 0)
                WriteVarintField(buffer, fieldNumber, value);
        }

        public static void WriteFloat(List<byte> buffer, int fieldNumber, float value)
        {
            if (value == 0f)
                return;
            WriteTag(buffer, fieldNumber, 5);
            WriteFixed32(buffer, new FloatBits { Float = value }.UInt32);
        }

        public static void WriteDouble(List<byte> buffer, int fieldNumber, double value)
        {
            if (value == 0d)
                return;
            WriteTag(buffer, fieldNumber, 1);
            WriteFixed64(buffer, new DoubleBits { Double = value }.UInt64);
        }

        public static void WriteString(List<byte> buffer, int fieldNumber, string value)
        {
            if (string.IsNullOrEmpty(value))
                return;
            WriteBytes(buffer, fieldNumber, Encoding.UTF8.GetBytes(value));
        }

        public static void WriteVector2(List<byte> buffer, int fieldNumber, Vector2 value)
        {
            var nested = new List<byte>(10);
            WriteFloat(nested, 1, value.x);
            WriteFloat(nested, 2, value.y);
            WriteBytes(buffer, fieldNumber, nested);
        }

        public static void WriteVector3(List<byte> buffer, int fieldNumber, Vector3 value)
        {
            var nested = new List<byte>(15);
            WriteFloat(nested, 1, value.x);
            WriteFloat(nested, 2, value.y);
            WriteFloat(nested, 3, value.z);
            WriteBytes(buffer, fieldNumber, nested);
        }

        public static void WriteQuaternion(List<byte> buffer, int fieldNumber, Quaternion value)
        {
            var nested = new List<byte>(20);
            WriteFloat(nested, 1, value.x);
            WriteFloat(nested, 2, value.y);
            WriteFloat(nested, 3, value.z);
            WriteFloat(nested, 4, value.w);
            WriteBytes(buffer, fieldNumber, nested);
        }

        public static void WriteColor(List<byte> buffer, int fieldNumber, Color value)
        {
            var nested = new List<byte>(20);
            WriteFloat(nested, 1, value.r);
            WriteFloat(nested, 2, value.g);
            WriteFloat(nested, 3, value.b);
            WriteFloat(nested, 4, value.a);
            WriteBytes(buffer, fieldNumber, nested);
        }

        public static void WriteBytes(List<byte> buffer, int fieldNumber, IList<byte> value)
        {
            if (value == null || value.Count == 0)
                return;
            WriteTag(buffer, fieldNumber, 2);
            WriteVarint(buffer, (ulong)value.Count);
            for (var i = 0; i < value.Count; i++)
                buffer.Add(value[i]);
        }

        internal static void WriteTag(List<byte> buffer, int fieldNumber, int wireType)
        {
            if (fieldNumber <= 0)
                throw new ArgumentOutOfRangeException(nameof(fieldNumber));
            WriteVarint(buffer, ((ulong)fieldNumber << 3) | (uint)wireType);
        }

        internal static void WriteVarint(List<byte> buffer, ulong value)
        {
            while (value >= 0x80)
            {
                buffer.Add((byte)((value & 0x7f) | 0x80));
                value >>= 7;
            }
            buffer.Add((byte)value);
        }

        private static void WriteVarintField(List<byte> buffer, int fieldNumber, ulong value)
        {
            WriteTag(buffer, fieldNumber, 0);
            WriteVarint(buffer, value);
        }

        private static void WriteFixed32(List<byte> buffer, uint value)
        {
            buffer.Add((byte)value);
            buffer.Add((byte)(value >> 8));
            buffer.Add((byte)(value >> 16));
            buffer.Add((byte)(value >> 24));
        }

        private static void WriteFixed64(List<byte> buffer, ulong value)
        {
            for (var i = 0; i < 8; i++)
                buffer.Add((byte)(value >> (8 * i)));
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct FloatBits
        {
            [FieldOffset(0)] public float Float;
            [FieldOffset(0)] public uint UInt32;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct DoubleBits
        {
            [FieldOffset(0)] public double Double;
            [FieldOffset(0)] public ulong UInt64;
        }
    }

    /// <summary>One decoded field occurrence used by generated Terun Protobuf readers.</summary>
    public readonly struct TerunProtobufField
    {
        internal TerunProtobufField(int number, int wireType, byte[] value)
        {
            Number = number;
            WireType = wireType;
            Value = value ?? Array.Empty<byte>();
        }

        public int Number { get; }
        public int WireType { get; }
        public byte[] Value { get; }
    }
}
