// Adapted from Moonholder Wuwa Mod Fixer v3.8.0.
// Original Author: Moonholder
// Original Project: https://github.com/Moonholder/Wuwa_Mod_Fixer
// Original License: GNU General Public License v3.0
//
// Ported to C# for Woju MOD Fixer. Preserve this attribution and the
// applicable GPL-3.0 notice when redistributing this adapted file.

using System.Buffers.Binary;
using System.IO.Compression;

namespace WuWa_MOD_WojuFixer.Core.RoverFix.ShapeKey;

public enum RoverRigKind : byte
{
    Unspecified = 0,
    Female = 1,
    Male = 2
}

public enum RoverVertexRole : byte
{
    Other = 0,
    FaceSkin = 1,
    TeethUpper = 2,
    TeethLower = 3,
    Eyes = 4
}

public sealed record ShapeKeyChannel(
    int Channel,
    uint[] VertexIds,
    ushort[] Values);

/// <summary>
/// Parsed Moonholder SKREF reference asset. Values in Channels contain six
/// half-float words per vertex (the V2 format stores the first three and
/// expands the remaining three to zero).
/// </summary>
public sealed class ShapeKeyReferenceAsset
{
    public required float[][] Positions { get; init; }
    public required ShapeKeyChannel[] Channels { get; init; }
    public required (float U, float V, uint Component)[] Surface { get; init; }
    public required byte[][] Vectors { get; init; }
    public required byte[][] Colors { get; init; }
    public required RoverRigKind RigKind { get; init; }
    public required RoverVertexRole[] Roles { get; init; }

    public bool IsFemale => RigKind == RoverRigKind.Female ||
        Positions.Length is >= 40000 and <= 45000;

    public bool IsMale => RigKind == RoverRigKind.Male ||
        Positions.Length is >= 65000 and <= 70000;

    public ShapeKeyChannel? FindChannel(int channel) =>
        Channels.FirstOrDefault(x => x.Channel == channel);
}

/// <summary>
/// Reader for SKREF1, SKREF2 and Brotli-compressed SKREF2B assets.
/// All integer fields are little-endian, matching Moonholder's binary format.
/// </summary>
public static class SkRefParser
{
    private static ReadOnlySpan<byte> MagicV1 => "SKREF1\0\0"u8;
    private static ReadOnlySpan<byte> MagicV2 => "SKREF2\0\0"u8;
    private static ReadOnlySpan<byte> MagicV2Brotli => "SKREF2B\0"u8;

    private const byte FlagVectors = 1 << 0;
    private const byte FlagColors = 1 << 1;
    private const byte FlagRoles = 1 << 2;

    // Prevent malformed files from causing unreasonable allocations.
    private const int MaxVertices = 2_000_000;
    private const int MaxChannels = 4096;

    public static ShapeKeyReferenceAsset ParseFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Parse(File.ReadAllBytes(path));
    }

    public static ShapeKeyReferenceAsset Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 8 && bytes[..8].SequenceEqual(MagicV2Brotli))
        {
            using var input = new MemoryStream(bytes[8..].ToArray(), writable: false);
            using var brotli = new BrotliStream(input, CompressionMode.Decompress, leaveOpen: false);
            using var output = new MemoryStream();
            brotli.CopyTo(output);
            return ParseV2(output.ToArray());
        }

        if (bytes.Length >= 8 && bytes[..8].SequenceEqual(MagicV2))
            return ParseV2(bytes);

        return ParseV1(bytes);
    }

    private static ShapeKeyReferenceAsset ParseV1(ReadOnlySpan<byte> data)
    {
        if (data.Length < 16 || !data[..8].SequenceEqual(MagicV1))
            throw new InvalidDataException("Not a recognized SKREF asset (expected SKREF1).");

        int positionCount = ReadCount(data, 8, "position");
        int channelCount = ReadCount(data, 12, "channel", MaxChannels);
        int cursor = 16;

        var positions = ReadPositions(data, ref cursor, positionCount);
        var channels = new ShapeKeyChannel[channelCount];

        for (int i = 0; i < channelCount; i++)
        {
            int channel = ReadInt32(data, ref cursor, "channel id");
            int count = ReadInt32(data, ref cursor, "channel vertex count");
            ValidateCount(count, "channel vertex", MaxVertices);

            var ids = new uint[count];
            for (int j = 0; j < count; j++)
                ids[j] = ReadUInt32(data, ref cursor, "channel vertex id");

            var values = new ushort[checked(count * 6)];
            for (int j = 0; j < values.Length; j++)
                values[j] = ReadUInt16(data, ref cursor, "channel value");

            channels[i] = new ShapeKeyChannel(channel, ids, values);
        }

        var surface = Array.Empty<(float U, float V, uint Component)>();
        var vectors = Array.Empty<byte[]>();
        var colors = Array.Empty<byte[]>();

        if (HasMagicAt(data, cursor, "SKUV1\0\0\0"u8))
        {
            cursor += 8;
            surface = new (float, float, uint)[positionCount];
            for (int i = 0; i < positionCount; i++)
            {
                float u = ReadSingle(data, ref cursor, "surface U");
                float v = ReadSingle(data, ref cursor, "surface V");
                uint component = ReadUInt32(data, ref cursor, "surface component");
                surface[i] = (u, v, component);
            }
        }

        if (HasMagicAt(data, cursor, "SKVT1\0\0\0"u8))
        {
            cursor += 8;
            vectors = new byte[positionCount][];
            for (int i = 0; i < positionCount; i++)
                vectors[i] = ReadBytes(data, ref cursor, 8, "reference vector").ToArray();
        }

        if (HasMagicAt(data, cursor, "SKCL1\0\0\0"u8))
        {
            cursor += 8;
            colors = new byte[positionCount][];
            for (int i = 0; i < positionCount; i++)
                colors[i] = ReadBytes(data, ref cursor, 4, "reference color").ToArray();
        }

        return new ShapeKeyReferenceAsset
        {
            Positions = positions,
            Channels = channels,
            Surface = surface,
            Vectors = vectors,
            Colors = colors,
            RigKind = InferRigKind(positionCount),
            Roles = Array.Empty<RoverVertexRole>()
        };
    }

    private static ShapeKeyReferenceAsset ParseV2(ReadOnlySpan<byte> data)
    {
        if (data.Length < 20 || !data[..8].SequenceEqual(MagicV2))
            throw new InvalidDataException("Invalid SKREF2 header.");

        var rigKind = data[8] switch
        {
            0 => RoverRigKind.Unspecified,
            1 => RoverRigKind.Female,
            2 => RoverRigKind.Male,
            var value => throw new InvalidDataException($"Invalid SKREF2 rig kind: {value}.")
        };

        byte flags = data[9];
        int cursor = 12;
        int positionCount = ReadCount(data, ref cursor, "position");
        int channelCount = ReadCount(data, ref cursor, "channel", MaxChannels);

        var positions = ReadPositions(data, ref cursor, positionCount);
        var surface = new (float U, float V, uint Component)[positionCount];

        for (int i = 0; i < positionCount; i++)
        {
            float u = HalfToSingle(ReadUInt16(data, ref cursor, "surface U"));
            float v = HalfToSingle(ReadUInt16(data, ref cursor, "surface V"));
            uint component = ReadByte(data, ref cursor, "surface component");
            surface[i] = (u, v, component);
        }

        var roles = Array.Empty<RoverVertexRole>();
        if ((flags & FlagRoles) != 0)
        {
            roles = new RoverVertexRole[positionCount];
            for (int i = 0; i < positionCount; i++)
            {
                byte role = ReadByte(data, ref cursor, "vertex role");
                if (role > (byte)RoverVertexRole.Eyes)
                    throw new InvalidDataException($"Invalid vertex role byte: {role}.");
                roles[i] = (RoverVertexRole)role;
            }
        }

        var vectors = Array.Empty<byte[]>();
        if ((flags & FlagVectors) != 0)
        {
            int count = ReadCount(data, ref cursor, "vector", MaxVertices);
            uint[] indices = ReadDeltaIndices(data, ref cursor, count, positionCount);
            vectors = new byte[positionCount][];
            for (int i = 0; i < positionCount; i++)
                vectors[i] = new byte[8];

            foreach (uint index in indices)
                vectors[index] = ReadBytes(data, ref cursor, 8, "vector payload").ToArray();
        }

        var colors = Array.Empty<byte[]>();
        if ((flags & FlagColors) != 0)
        {
            int count = ReadCount(data, ref cursor, "color", MaxVertices);
            uint[] indices = ReadDeltaIndices(data, ref cursor, count, positionCount);
            colors = new byte[positionCount][];
            for (int i = 0; i < positionCount; i++)
                colors[i] = new byte[4];

            foreach (uint index in indices)
                colors[index] = ReadBytes(data, ref cursor, 4, "color payload").ToArray();
        }

        var channels = new ShapeKeyChannel[channelCount];
        for (int i = 0; i < channelCount; i++)
        {
            int channel = ReadInt32(data, ref cursor, "channel id");
            int count = ReadInt32(data, ref cursor, "channel vertex count");
            ValidateCount(count, "channel vertex", MaxVertices);
            uint[] ids = ReadDeltaIndices(data, ref cursor, count, positionCount);

            var values = new ushort[checked(count * 6)];
            for (int vertex = 0; vertex < count; vertex++)
            {
                values[vertex * 6] = ReadUInt16(data, ref cursor, "channel X");
                values[vertex * 6 + 1] = ReadUInt16(data, ref cursor, "channel Y");
                values[vertex * 6 + 2] = ReadUInt16(data, ref cursor, "channel Z");
                // SKREF2 stores only XYZ; the legacy six-half representation
                // is retained in memory with the final three values zeroed.
            }

            channels[i] = new ShapeKeyChannel(channel, ids, values);
        }

        return new ShapeKeyReferenceAsset
        {
            Positions = positions,
            Channels = channels,
            Surface = surface,
            Vectors = vectors,
            Colors = colors,
            RigKind = rigKind,
            Roles = roles
        };
    }

    private static float[][] ReadPositions(ReadOnlySpan<byte> data, ref int cursor, int count)
    {
        var positions = new float[count][];
        for (int i = 0; i < count; i++)
        {
            positions[i] =
            [
                ReadSingle(data, ref cursor, "position X"),
                ReadSingle(data, ref cursor, "position Y"),
                ReadSingle(data, ref cursor, "position Z")
            ];
        }
        return positions;
    }

    private static uint[] ReadDeltaIndices(
        ReadOnlySpan<byte> data, ref int cursor, int count, int vertexLimit)
    {
        var ids = new uint[count];
        uint previous = 0;

        for (int i = 0; i < count; i++)
        {
            uint delta = ReadVarInt(data, ref cursor);
            try { previous = checked(previous + delta); }
            catch (OverflowException ex)
            {
                throw new InvalidDataException("Delta-coded vertex index overflow.", ex);
            }

            if (previous >= vertexLimit)
                throw new InvalidDataException($"Vertex index {previous} is outside the {vertexLimit}-vertex reference.");

            if (i > 0 && previous <= ids[i - 1])
                throw new InvalidDataException("Delta-coded vertex indices are not strictly increasing.");

            ids[i] = previous;
        }

        return ids;
    }

    private static uint ReadVarInt(ReadOnlySpan<byte> data, ref int cursor)
    {
        uint value = 0;
        int shift = 0;

        while (true)
        {
            byte b = ReadByte(data, ref cursor, "varint");
            if (shift >= 32 || (shift == 28 && (b & 0xF0) != 0))
                throw new InvalidDataException("SKREF varint overflow.");

            value |= (uint)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
                return value;

            shift += 7;
        }
    }

    private static int ReadCount(
        ReadOnlySpan<byte> data, int offset, string label, int maximum = MaxVertices)
    {
        if (offset < 0 || offset > data.Length - 4)
            throw new InvalidDataException($"Truncated {label} count.");
        uint value = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset, 4));
        if (value > maximum || value > int.MaxValue)
            throw new InvalidDataException($"Unreasonable {label} count: {value}.");
        return (int)value;
    }

    private static int ReadCount(
        ReadOnlySpan<byte> data, ref int cursor, string label, int maximum = MaxVertices)
    {
        int value = ReadInt32(data, ref cursor, $"{label} count");
        ValidateCount(value, label, maximum);
        return value;
    }

    private static void ValidateCount(int count, string label, int maximum)
    {
        if (count < 0 || count > maximum)
            throw new InvalidDataException($"Invalid {label} count: {count}.");
    }

    private static int ReadInt32(ReadOnlySpan<byte> data, ref int cursor, string label)
    {
        EnsureAvailable(data, cursor, 4, label);
        int value = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(cursor, 4));
        cursor += 4;
        return value;
    }

    private static uint ReadUInt32(ReadOnlySpan<byte> data, ref int cursor, string label)
    {
        EnsureAvailable(data, cursor, 4, label);
        uint value = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(cursor, 4));
        cursor += 4;
        return value;
    }

    private static ushort ReadUInt16(ReadOnlySpan<byte> data, ref int cursor, string label)
    {
        EnsureAvailable(data, cursor, 2, label);
        ushort value = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(cursor, 2));
        cursor += 2;
        return value;
    }

    private static float ReadSingle(ReadOnlySpan<byte> data, ref int cursor, string label)
    {
        EnsureAvailable(data, cursor, 4, label);
        float value = BitConverter.Int32BitsToSingle(
            BinaryPrimitives.ReadInt32LittleEndian(data.Slice(cursor, 4)));
        cursor += 4;
        return value;
    }

    private static byte ReadByte(ReadOnlySpan<byte> data, ref int cursor, string label)
    {
        EnsureAvailable(data, cursor, 1, label);
        return data[cursor++];
    }

    private static ReadOnlySpan<byte> ReadBytes(
        ReadOnlySpan<byte> data, ref int cursor, int length, string label)
    {
        EnsureAvailable(data, cursor, length, label);
        var result = data.Slice(cursor, length);
        cursor += length;
        return result;
    }

    private static void EnsureAvailable(
        ReadOnlySpan<byte> data, int cursor, int length, string label)
    {
        if (length < 0 || cursor < 0 || cursor > data.Length - length)
            throw new InvalidDataException($"Truncated SKREF data while reading {label}.");
    }

    private static bool HasMagicAt(ReadOnlySpan<byte> data, int offset, ReadOnlySpan<byte> magic) =>
        offset >= 0 && offset <= data.Length - magic.Length &&
        data.Slice(offset, magic.Length).SequenceEqual(magic);

    private static RoverRigKind InferRigKind(int vertexCount) =>
        vertexCount is >= 40000 and <= 45000 ? RoverRigKind.Female :
        vertexCount is >= 65000 and <= 70000 ? RoverRigKind.Male :
        RoverRigKind.Unspecified;

    private static float HalfToSingle(ushort value) =>
        (float)BitConverter.UInt16BitsToHalf(value);
}
