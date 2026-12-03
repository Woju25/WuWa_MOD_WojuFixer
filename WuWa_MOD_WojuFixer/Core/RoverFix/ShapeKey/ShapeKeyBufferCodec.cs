// Adapted from Moonholder Wuwa Mod Fixer v3.8.0.
// Original Author: Moonholder
// Original Project: https://github.com/Moonholder/Wuwa_Mod_Fixer
// Original License: GNU General Public License v3.0
// C# port for Woju MOD Fixer. Preserve this notice when redistributing.

using System.Buffers.Binary;

namespace WuWa_MOD_WojuFixer.Core.RoverFix.ShapeKey;

/// <summary>
/// Reads and writes the 128-u32-per-batch ShapeKeyOffset layout.
/// The first 127 entries are channel start offsets; slot 127 is batch total.
/// </summary>
public static class ShapeKeyBufferCodec
{
    public const int BytesPerBatch = ShapeKeyBatchData.SlotCount * sizeof(uint);
    public const int MaxChannelsPerBatch = ShapeKeyBatchData.ChannelSlotCount;

    public static ShapeKeyBufferLayout DetectLayout(ReadOnlySpan<byte> offsetBuffer)
    {
        if (offsetBuffer.IsEmpty || offsetBuffer.Length % BytesPerBatch != 0)
            return ShapeKeyBufferLayout.Malformed;

        return offsetBuffer.Length == BytesPerBatch
            ? ShapeKeyBufferLayout.Legacy
            : ShapeKeyBufferLayout.Modern;
    }

    public static uint[] ReadBatchOffsets(ReadOnlySpan<byte> offsetBuffer, int batchIndex)
    {
        if (batchIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(batchIndex));

        int start = checked(batchIndex * BytesPerBatch);
        if (start > offsetBuffer.Length - BytesPerBatch)
            throw new InvalidDataException($"ShapeKey batch {batchIndex} is outside the offset buffer.");

        var offsets = new uint[ShapeKeyBatchData.SlotCount];
        for (int i = 0; i < offsets.Length; i++)
            offsets[i] = BinaryPrimitives.ReadUInt32LittleEndian(
                offsetBuffer.Slice(start + i * sizeof(uint), sizeof(uint)));

        ValidateMonotonicOffsets(offsets, batchIndex);
        return offsets;
    }

    public static byte[] WriteOffsetBuffer(IReadOnlyList<ShapeKeyBatchData> batches)
    {
        ArgumentNullException.ThrowIfNull(batches);
        if (batches.Count == 0)
            throw new ArgumentException("At least one ShapeKey batch is required.", nameof(batches));

        var output = new byte[checked(batches.Count * BytesPerBatch)];
        for (int batchIndex = 0; batchIndex < batches.Count; batchIndex++)
        {
            var batch = batches[batchIndex];
            if (batch.Offsets.Length != ShapeKeyBatchData.SlotCount)
                throw new InvalidDataException($"Batch {batchIndex} must contain exactly 128 offset slots.");

            ValidateMonotonicOffsets(batch.Offsets, batchIndex);
            for (int i = 0; i < batch.Offsets.Length; i++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(
                    output.AsSpan(batchIndex * BytesPerBatch + i * sizeof(uint), sizeof(uint)),
                    batch.Offsets[i]);
            }
        }

        return output;
    }

    public static IReadOnlyList<ShapeKeyBatchData> ReadBatches(
        ReadOnlySpan<byte> offsetBuffer,
        ReadOnlySpan<byte> vertexIdBuffer,
        ReadOnlySpan<byte> vertexOffsetBuffer,
        int offsetStride = 12)
    {
        if (offsetStride <= 0)
            throw new ArgumentOutOfRangeException(nameof(offsetStride));
        var layout = DetectLayout(offsetBuffer);
        if (layout == ShapeKeyBufferLayout.Malformed)
            throw new InvalidDataException("ShapeKeyOffset buffer is not a whole number of 512-byte batches.");
        if (vertexIdBuffer.Length % sizeof(uint) != 0)
            throw new InvalidDataException("ShapeKeyVertexId buffer length is not divisible by four.");
        if (vertexOffsetBuffer.Length % offsetStride != 0)
            throw new InvalidDataException($"ShapeKeyVertexOffset buffer length is not divisible by stride {offsetStride}.");

        int batchCount = offsetBuffer.Length / BytesPerBatch;
        var batches = new List<ShapeKeyBatchData>(batchCount);
        int globalVertexBase = 0;

        for (int b = 0; b < batchCount; b++)
        {
            uint[] offsets = ReadBatchOffsets(offsetBuffer, b);
            uint batchTotal = offsets[^1];
            if (batchTotal > int.MaxValue)
                throw new InvalidDataException($"Batch {b} vertex total exceeds supported range.");

            var batch = new ShapeKeyBatchData
            {
                BatchIndex = b,
                Offsets = offsets
            };

            for (int channel = 0; channel < MaxChannelsPerBatch; channel++)
            {
                int start = checked((int)offsets[channel]);
                int end = checked((int)offsets[channel + 1]);
                int count = end - start;
                if (count == 0)
                    continue;

                int globalStart = checked(globalVertexBase + start);
                int globalEnd = checked(globalVertexBase + end);
                int idByteStart = checked(globalStart * sizeof(uint));
                int idByteLength = checked(count * sizeof(uint));
                int valueByteStart = checked(globalStart * offsetStride);
                int valueByteLength = checked(count * offsetStride);

                if (idByteStart < 0 || idByteStart > vertexIdBuffer.Length - idByteLength ||
                    valueByteStart < 0 || valueByteStart > vertexOffsetBuffer.Length - valueByteLength)
                    throw new InvalidDataException($"Batch {b}, channel {channel} references data outside its buffers.");

                var data = new ShapeKeyChannelData { ChannelIndex = b * MaxChannelsPerBatch + channel };
                for (int i = 0; i < count; i++)
                {
                    uint id = BinaryPrimitives.ReadUInt32LittleEndian(
                        vertexIdBuffer.Slice(idByteStart + i * sizeof(uint), sizeof(uint)));
                    data.Vertices.Add(new ShapeKeyVertexPayload(
                        id,
                        vertexOffsetBuffer.Slice(valueByteStart + i * offsetStride, offsetStride).ToArray()));
                }
                batch.Channels.Add(data);
            }

            batches.Add(batch);
            globalVertexBase = checked(globalVertexBase + (int)batchTotal);
        }

        return batches;
    }

    private static void ValidateMonotonicOffsets(ReadOnlySpan<uint> offsets, int batchIndex)
    {
        if (offsets.Length != ShapeKeyBatchData.SlotCount)
            throw new InvalidDataException($"Batch {batchIndex} does not have 128 slots.");

        for (int i = 1; i < offsets.Length; i++)
        {
            if (offsets[i] < offsets[i - 1])
                throw new InvalidDataException($"Batch {batchIndex} offsets are not monotonic at slot {i}.");
        }
    }
}
