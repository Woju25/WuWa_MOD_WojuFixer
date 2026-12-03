// Adapted from Moonholder Wuwa Mod Fixer v3.8.0 rebuilder.rs.
// Original Author: Moonholder
// Original Project: https://github.com/Moonholder/Wuwa_Mod_Fixer
// Original License: GNU General Public License v3.0
// C# port for Woju MOD Fixer. Preserve this notice when redistributing.

using System.Buffers.Binary;

namespace WuWa_MOD_WojuFixer.Core.RoverFix.ShapeKey;

public static class LegacyShapeKeyNormalizer
{
    /// <summary>
    /// Moonholder's legacy migration: old WWMI 1.0-1.1 exports stored chest
    /// physics in channels 72..85; later generations use 91..104.
    /// </summary>
    public static IReadOnlyDictionary<int, ShapeKeyChannelData> RelocateLegacyChestChannels(
        IReadOnlyDictionary<int, ShapeKeyChannelData> source,
        ReadOnlySpan<byte> positionBuffer,
        int positionStride = 12)
    {
        ArgumentNullException.ThrowIfNull(source);
        var result = source.ToDictionary(pair => pair.Key, pair => Clone(pair.Value));

        if (result.ContainsKey(86) || !result.TryGetValue(72, out var channel72))
            return result;

        int maxChannel = result.Keys.DefaultIfEmpty(0).Max();
        bool isChestLayout;

        if (maxChannel <= 85)
        {
            isChestLayout = true;
        }
        else if (positionBuffer.Length > 0 && positionStride >= 12)
        {
            // Match Moonholder's f32 accumulation exactly. Non-finite values
            // are not filtered: they propagate through the average as in Rust.
            float zSum = 0;
            int zCount = 0;
            foreach (var vertex in channel72.Vertices)
            {
                long offset = (long)vertex.VertexId * 12 + 8;
                if (offset < 0 || offset + 4 > positionBuffer.Length)
                    continue;
                float z = BitConverter.Int32BitsToSingle(
                    BinaryPrimitives.ReadInt32LittleEndian(positionBuffer.Slice((int)offset, 4)));
                zSum += z;
                zCount++;
            }
            isChestLayout = zCount > 0 && zSum / zCount < 125.0f;
        }
        else
        {
            isChestLayout = maxChannel <= 86;
        }

        if (!isChestLayout)
            return result;

        for (int i = 0; i < 14; i++)
        {
            int oldChannel = 72 + i;
            int targetChannel = 91 + i;
            if (result.Remove(oldChannel, out var data))
            {
                data.ChannelIndex = targetChannel;
                result[targetChannel] = data;
            }
        }

        return result;
    }

    /// <summary>
    /// Standard convention: channel 2 looks left (negative X), channel 3
    /// looks right (positive X). Swap only when their mean X directions are
    /// clearly inverted, matching Moonholder's 0.05 threshold.
    /// </summary>
    public static void NormalizeHorizontalGaze(
        IDictionary<int, ShapeKeyChannelData> channels,
        int displacementStride = 12)
    {
        ArgumentNullException.ThrowIfNull(channels);
        if (displacementStride < 4 || !channels.TryGetValue(2, out var left) ||
            !channels.TryGetValue(3, out var right))
            return;

        double meanLeft = MeanX(left, displacementStride);
        double meanRight = MeanX(right, displacementStride);
        if (meanLeft > 0.05 && meanRight < -0.05)
        {
            channels[2] = Clone(right, 2);
            channels[3] = Clone(left, 3);
        }
    }

    private static double MeanX(ShapeKeyChannelData channel, int stride)
    {
        // Match Moonholder calculate_mean_x: f32 sum, count every readable
        // half-float (including NaN/Infinity), and let IEEE arithmetic decide
        // whether the orientation threshold is met.
        float sum = 0;
        int count = 0;
        foreach (var vertex in channel.Vertices)
        {
            if (vertex.Displacement.Length < 2)
                continue;
            ushort half = BinaryPrimitives.ReadUInt16LittleEndian(vertex.Displacement);
            float x = (float)BitConverter.UInt16BitsToHalf(half);
            sum += x;
            count++;
        }
        return count == 0 ? 0 : sum / count;
    }

    private static ShapeKeyChannelData Clone(ShapeKeyChannelData source, int? channelIndex = null)
    {
        var clone = new ShapeKeyChannelData
        {
            ChannelIndex = channelIndex ?? source.ChannelIndex
        };
        foreach (var vertex in source.Vertices)
            clone.Vertices.Add(new ShapeKeyVertexPayload(vertex.VertexId, vertex.Displacement.ToArray()));
        return clone;
    }
}
