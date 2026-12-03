// Adapted from Moonholder Wuwa Mod Fixer v3.8.0 rebuilder.rs.
// Original Author: Moonholder
// Original Project: https://github.com/Moonholder/Wuwa_Mod_Fixer
// Original License: GNU General Public License v3.0
// C# port for Woju MOD Fixer. Preserve this notice when redistributing.

using System.Buffers.Binary;

namespace WuWa_MOD_WojuFixer.Core.RoverFix.ShapeKey;

/// <summary>
/// Reconstructs the packed WWMI offset, vertex-id and vertex-offset buffers.
/// Each batch contains 127 channel slots followed by the batch vertex total.
/// </summary>
public static class ShapeKeyBufferBuilder
{
    public static ShapeKeyRebuildResult Build(
        IReadOnlyDictionary<int, ShapeKeyChannelData> channels,
        int batchCount,
        int offsetStride = 12)
    {
        ArgumentNullException.ThrowIfNull(channels);
        if (batchCount < 1)
            throw new ArgumentOutOfRangeException(nameof(batchCount));
        if (offsetStride <= 0)
            throw new ArgumentOutOfRangeException(nameof(offsetStride));

        int capacity = checked(batchCount * ShapeKeyBatchData.ChannelSlotCount);
        if (channels.Keys.Any(channel => channel < 0 || channel >= capacity))
            throw new InvalidDataException($"A ShapeKey channel is outside the {capacity}-channel output capacity.");

        var offsets = new byte[checked(batchCount * ShapeKeyBufferCodec.BytesPerBatch)];
        using var idStream = new MemoryStream();
        using var valueStream = new MemoryStream();
        var batchCounts = new uint[batchCount];

        for (int batch = 0; batch < batchCount; batch++)
        {
            uint runningTotal = 0;
            int batchStart = batch * ShapeKeyBatchData.ChannelSlotCount;
            int offsetBase = batch * ShapeKeyBufferCodec.BytesPerBatch;

            // Slot zero is always the first channel's starting vertex offset.
            BinaryPrimitives.WriteUInt32LittleEndian(offsets.AsSpan(offsetBase, 4), 0);

            for (int slot = 0; slot < ShapeKeyBatchData.ChannelSlotCount; slot++)
            {
                int channelId = batchStart + slot;
                if (channels.TryGetValue(channelId, out var channel))
                {
                    ValidateChannel(channel, offsetStride, channelId);
                    runningTotal = checked(runningTotal + (uint)channel.VertexCount);
                    foreach (var vertex in channel.Vertices)
                    {
                        Span<byte> id = stackalloc byte[4];
                        BinaryPrimitives.WriteUInt32LittleEndian(id, vertex.VertexId);
                        idStream.Write(id);
                        valueStream.Write(vertex.Displacement);
                    }
                }

                // Next slot offset; slot 127 becomes total for this batch.
                BinaryPrimitives.WriteUInt32LittleEndian(
                    offsets.AsSpan(offsetBase + (slot + 1) * 4, 4),
                    runningTotal);
            }

            batchCounts[batch] = runningTotal;
        }

        return new ShapeKeyRebuildResult(
            offsets,
            idStream.ToArray(),
            valueStream.ToArray(),
            batchCounts[0],
            batchCounts.Length > 1 ? batchCounts[1] : 0);
    }

    private static void ValidateChannel(ShapeKeyChannelData channel, int stride, int channelId)
    {
        if (channel.ChannelIndex != channelId)
            throw new InvalidDataException($"Channel key {channelId} contains mismatched channel index {channel.ChannelIndex}.");

        foreach (var vertex in channel.Vertices)
        {
            if (vertex.Displacement is null || vertex.Displacement.Length != stride)
                throw new InvalidDataException(
                    $"Channel {channelId}, vertex {vertex.VertexId} has a displacement payload with invalid stride.");
        }
    }
}
