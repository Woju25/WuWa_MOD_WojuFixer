// Adapted from Moonholder Wuwa Mod Fixer v3.8.0 rebuilder.rs/config_loader.rs.
// Original Author: Moonholder
// Original Project: https://github.com/Moonholder/Wuwa_Mod_Fixer
// Original License: GNU General Public License v3.0
// C# port for Woju MOD Fixer. Preserve this notice when redistributing.

using System.Buffers.Binary;

namespace WuWa_MOD_WojuFixer.Core.RoverFix.ShapeKey;

public enum ShapeKeySymmetryFilter
{
    All,
    Left,
    Right
}

public sealed record ShapeKeyRemapTarget(int TargetChannel, ShapeKeySymmetryFilter Filter);

public static class ShapeKeyExpressionRemapper
{
    /// <summary>
    /// Parses Moonholder's compact mapping syntax, e.g.
    /// "0:0L,0:1R,12:22L,12:23R". L/R split by the sign of vertex position X.
    /// </summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<ShapeKeyRemapTarget>> Parse(string? expression)
    {
        var map = new Dictionary<int, List<ShapeKeyRemapTarget>>();
        if (string.IsNullOrWhiteSpace(expression))
            return new Dictionary<int, IReadOnlyList<ShapeKeyRemapTarget>>();

        foreach (string item in expression.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] pair = item.Split(':', 2, StringSplitOptions.TrimEntries);
            if (pair.Length != 2 ||
                !int.TryParse(pair[0], out int source) || source < 0 ||
                !TryParseTarget(pair[1], out var target))
                throw new FormatException($"Invalid ShapeKey expression remap entry: '{item}'.");

            if (!map.TryGetValue(source, out var list))
                map[source] = list = [];
            list.Add(target);
        }

        return map.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<ShapeKeyRemapTarget>)pair.Value.AsReadOnly());
    }

    public static Dictionary<int, ShapeKeyChannelData> Apply(
        IReadOnlyDictionary<int, ShapeKeyChannelData> source,
        IReadOnlyDictionary<int, IReadOnlyList<ShapeKeyRemapTarget>> mapping,
        ReadOnlySpan<byte> positionBuffer,
        IReadOnlySet<int>? customChannelIds = null,
        int positionStride = 12)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(mapping);
        var output = new Dictionary<int, ShapeKeyChannelData>();

        foreach (var pair in source.OrderBy(pair => pair.Key))
        {
            int oldChannel = pair.Key;
            ShapeKeyChannelData channel = pair.Value;

            if (customChannelIds?.Contains(oldChannel) == true)
            {
                output[oldChannel] = Clone(channel, oldChannel);
                continue;
            }

            if (!mapping.TryGetValue(oldChannel, out var targets))
            {
                output[oldChannel] = Clone(channel, oldChannel);
                continue;
            }

            foreach (var target in targets)
            {
                if (customChannelIds?.Contains(target.TargetChannel) == true)
                    continue;

                ShapeKeyChannelData mapped = target.Filter switch
                {
                    ShapeKeySymmetryFilter.Left when positionBuffer.Length > 0 =>
                        FilterBySide(channel, target.TargetChannel, positionBuffer, positionStride, keepLeft: true),
                    ShapeKeySymmetryFilter.Right when positionBuffer.Length > 0 =>
                        FilterBySide(channel, target.TargetChannel, positionBuffer, positionStride, keepLeft: false),
                    _ => Clone(channel, target.TargetChannel)
                };

                // Match Moonholder: a real channel wins over a <=2-vertex stub.
                if (mapped.VertexCount > 2 ||
                    !output.TryGetValue(target.TargetChannel, out var existing) ||
                    existing.VertexCount <= 2)
                    output[target.TargetChannel] = mapped;
            }
        }

        return output;
    }

    private static bool TryParseTarget(string raw, out ShapeKeyRemapTarget target)
    {
        string text = raw.Trim();
        var filter = ShapeKeySymmetryFilter.All;
        if (text.EndsWith('L') || text.EndsWith('l'))
        {
            filter = ShapeKeySymmetryFilter.Left;
            text = text[..^1].Trim();
        }
        else if (text.EndsWith('R') || text.EndsWith('r'))
        {
            filter = ShapeKeySymmetryFilter.Right;
            text = text[..^1].Trim();
        }
        else if (text.EndsWith('A') || text.EndsWith('a'))
        {
            text = text[..^1].Trim();
        }

        if (int.TryParse(text, out int channel) && channel >= 0)
        {
            target = new ShapeKeyRemapTarget(channel, filter);
            return true;
        }

        target = new ShapeKeyRemapTarget(0, ShapeKeySymmetryFilter.All);
        return false;
    }

    private static ShapeKeyChannelData FilterBySide(
        ShapeKeyChannelData source,
        int targetChannel,
        ReadOnlySpan<byte> positions,
        int positionStride,
        bool keepLeft)
    {
        var result = new ShapeKeyChannelData { ChannelIndex = targetChannel };
        if (positionStride < 4)
            return Clone(source, targetChannel);

        foreach (var vertex in source.Vertices)
        {
            long offset = (long)vertex.VertexId * positionStride;
            bool keep = true;
            if (offset >= 0 && offset + 4 <= positions.Length)
            {
                float x = BitConverter.Int32BitsToSingle(
                    BinaryPrimitives.ReadInt32LittleEndian(positions.Slice((int)offset, 4)));
                if (float.IsFinite(x))
                    keep = keepLeft ? x <= 0 : x >= 0;
            }

            if (keep)
                result.Vertices.Add(new ShapeKeyVertexPayload(vertex.VertexId, vertex.Displacement.ToArray()));
        }

        return result;
    }

    private static ShapeKeyChannelData Clone(ShapeKeyChannelData source, int targetChannel)
    {
        var clone = new ShapeKeyChannelData { ChannelIndex = targetChannel };
        foreach (var vertex in source.Vertices)
            clone.Vertices.Add(new ShapeKeyVertexPayload(vertex.VertexId, vertex.Displacement.ToArray()));
        return clone;
    }
}
