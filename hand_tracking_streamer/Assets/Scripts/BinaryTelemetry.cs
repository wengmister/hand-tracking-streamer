using System;
using System.Buffers.Binary;
using UnityEngine;

// HTSB v2. The sender copies the reusable capture buffer before returning.
internal static class BinaryTelemetry
{
    public const int HeaderBytes = 24;
    public const int HeadBytes = HeaderBytes + 7 * sizeof(float);
    public const int JointCount = 21;
    public const int HandBytes = HeadBytes + JointCount * 3 * sizeof(float);

    public const int BodyCount = 18;
    public const int BodyBytes = HeaderBytes + 4 + BodyCount * 12;

    public static void WriteLost(byte[] buffer, bool right, uint sequence, ulong timestampNs)
    {
        if (buffer.Length != HeaderBytes) throw new ArgumentException("Expected header only.");
        WriteHeader(buffer, right ? (byte)2 : (byte)1, 0, sequence, timestampNs);
    }

    public static void WriteBody(byte[] buffer, uint sequence, ulong timestampNs,
                                 bool confident, uint valid, Vector3[] positions)
    {
        if (buffer.Length != BodyBytes || positions.Length != BodyCount)
            throw new ArgumentException("Invalid HTSB body frame.");
        ushort flags = valid == 0 ? (ushort)0 : (ushort)(confident ? 9 : 1);
        WriteHeader(buffer, 4, flags, sequence, timestampNs);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(HeaderBytes), valid);
        for (int i = 0; i < BodyCount; ++i)
            WriteVector(buffer, HeaderBytes + 4 + i * 12, positions[i]);
    }

    public static void WriteHand(byte[] buffer, bool right, uint sequence, ulong timestampNs,
                                 Pose wrist, Vector3[] landmarks, bool confident)
    {
        if (buffer.Length != HandBytes || landmarks.Length != JointCount)
            throw new ArgumentException("Expected one complete HTSB hand frame.");

        WriteHeader(buffer, right ? (byte)2 : (byte)1, (ushort)(confident ? 15 : 7), sequence, timestampNs);
        WritePose(buffer, wrist.position, wrist.rotation);
        for (int i = 0; i < JointCount; ++i)
            WriteVector(buffer, HeadBytes + i * 12, landmarks[i]);
    }

    public static void WriteHead(byte[] buffer, uint sequence, ulong timestampNs,
                                 Vector3 position, Quaternion rotation)
    {
        if (buffer.Length != HeadBytes)
            throw new ArgumentException("Expected one HTSB head frame.");

        WriteHeader(buffer, 3, 1, sequence, timestampNs);
        WritePose(buffer, position, rotation);
    }

    private static void WriteHeader(byte[] buffer, byte type, ushort flags, uint sequence, ulong timestampNs)
    {
        buffer[0] = (byte)'H';
        buffer[1] = (byte)'T';
        buffer[2] = (byte)'S';
        buffer[3] = (byte)'B';
        buffer[4] = 2;
        buffer[5] = type;
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(6), flags);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(8), (uint)(buffer.Length - HeaderBytes));
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(12), sequence);
        BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(16), timestampNs);
    }

    private static void WritePose(byte[] buffer, Vector3 position, Quaternion rotation)
    {
        WriteVector(buffer, HeaderBytes, position);
        WriteFloat(buffer, HeaderBytes + 12, rotation.x);
        WriteFloat(buffer, HeaderBytes + 16, rotation.y);
        WriteFloat(buffer, HeaderBytes + 20, rotation.z);
        WriteFloat(buffer, HeaderBytes + 24, rotation.w);
    }

    private static void WriteVector(byte[] buffer, int offset, Vector3 vector)
    {
        WriteFloat(buffer, offset, vector.x);
        WriteFloat(buffer, offset + 4, vector.y);
        WriteFloat(buffer, offset + 8, vector.z);
    }

    private static void WriteFloat(byte[] buffer, int offset, float value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset), BitConverter.SingleToInt32Bits(value));
    }
}
