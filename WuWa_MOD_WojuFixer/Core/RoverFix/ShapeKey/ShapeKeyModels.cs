// Adapted from Moonholder Wuwa Mod Fixer v3.8.0.
// Original Author: Moonholder
// Original Project: https://github.com/Moonholder/Wuwa_Mod_Fixer
// Original License: GNU General Public License v3.0
// C# port for Woju MOD Fixer. Preserve this notice when redistributing.

namespace WuWa_MOD_WojuFixer.Core.RoverFix.ShapeKey;

public enum ShapeKeyBufferLayout
{
    Legacy,
    Modern,
    Malformed
}

public sealed record ShapeKeyVertexPayload(
    uint VertexId,
    byte[] Displacement);

public sealed class ShapeKeyChannelData
{
    public int ChannelIndex { get; init; }
    public List<ShapeKeyVertexPayload> Vertices { get; } = [];
    public int VertexCount => Vertices.Count;
}

public sealed class ShapeKeyBatchData
{
    public const int SlotCount = 128;
    public const int ChannelSlotCount = 127;

    public int BatchIndex { get; init; }
    public uint[] Offsets { get; init; } = new uint[SlotCount];
    public List<ShapeKeyChannelData> Channels { get; } = [];

    /// <summary>The final offset slot stores the total number of vertices in this batch.</summary>
    public uint TotalVertexCount => Offsets[ChannelSlotCount];
}

public sealed class ShapeKeyBufferSet
{
    public required ShapeKeyBufferLayout Layout { get; init; }
    public required IReadOnlyList<ShapeKeyBatchData> Batches { get; init; }
    public required byte[] VertexIdBuffer { get; init; }
    public required byte[] VertexOffsetBuffer { get; init; }
    public int OffsetStride { get; init; } = 12;
}

public sealed record ShapeKeyRebuildResult(
    byte[] OffsetBuffer,
    byte[] VertexIdBuffer,
    byte[] VertexOffsetBuffer,
    uint Batch0VertexCount,
    uint Batch1VertexCount);
