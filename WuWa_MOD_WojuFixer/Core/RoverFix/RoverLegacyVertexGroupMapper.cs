// Adapted from Moonholder Wuwa Mod Fixer v3.8.0 vertex_remap.rs and config.yml.
// Original Author: Moonholder
// Original Project: https://github.com/Moonholder/Wuwa_Mod_Fixer
// Original License: GNU General Public License v3.0

using System.Text.RegularExpressions;
using WuWa_MOD_WojuFixer.Core.RoverFix.Configuration;

namespace WuWa_MOD_WojuFixer.Core.RoverFix;

/// <summary>
/// Applies the exact profile-specific global or component-derived VG remaps.
/// Each Rover outfit is an independent profile; no Female Regular map is shared
/// with Female Academy.
/// </summary>
public static class RoverLegacyVertexGroupMapper
{
    private const int ForwardBlockEntries = 512;
    private static readonly Regex Section = new(
        @"(?ims)^\[(?<name>[^\]\r\n]+)\]\s*\r?\n(?<body>.*?)(?=^\s*\[[^\]\r\n]+\]\s*(?:\r?$)|\z)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Filename = new(
        @"(?im)^\s*filename\s*=\s*[""]?(?<file>[^"";\r\n]+?\.buf)[""]?\s*(?:;.*)?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Stride = new(
        @"(?im)^\s*stride\s*=\s*(?<stride>\d+)\s*(?:;.*)?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Component = new(
        @"(?im)^\s*\[TextureOverrideComponent(?<id>\d+)\]\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex VgOffset = new(
        @"(?im)^\s*\$?\\?WWMIv1\\vg_offset\s*=\s*(?<offset>\d+)");

    public static int Apply(string baseDirectory, string ini, RoverProfileDefinition profile, Action<string>? log = null)
    {
        if (!RoverProfileRules.VertexGroups.TryGetValue(profile.Id, out var profileRules) || profileRules.Count == 0)
            return 0;

        var hashes = Regex.Matches(ini, @"(?im)^\s*hash\s*=\s*(?<hash>[0-9a-f]{8})")
            .Select(m => m.Groups["hash"].Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var componentOffsets = ParseComponentVgOffsets(ini);
        var composite = new Dictionary<ushort, ushort>();
        int selectedRules = 0;
        foreach (var rule in profileRules)
        {
            if (!rule.TriggerHashes.Overlaps(hashes))
                continue;
            selectedRules++;
            var step = BuildEffectiveMap(rule, componentOffsets, log);
            Compose(composite, step);
        }

        if (selectedRules == 0 || composite.Count == 0)
            return 0;

        int changedEntries = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match section in Section.Matches(ini))
        {
            string name = section.Groups["name"].Value.Trim();
            if (!name.StartsWith("ResourceBlendBuffer", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Override", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("RW", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("NoStride", StringComparison.OrdinalIgnoreCase))
                continue;

            var file = Filename.Match(section.Groups["body"].Value);
            var strideMatch = Stride.Match(section.Groups["body"].Value);
            if (!file.Success || !strideMatch.Success ||
                !int.TryParse(strideMatch.Groups["stride"].Value, out int stride) ||
                stride < 8 || stride % 2 != 0)
                continue;

            string relative = file.Groups["file"].Value.Trim().Trim('"');
            string blendPath = Path.GetFullPath(Path.Combine(baseDirectory, relative));
            if (!seen.Add(blendPath) || !File.Exists(blendPath))
                continue;

            byte[] blend = File.ReadAllBytes(blendPath);
            if (blend.Length % stride != 0)
            {
                log?.Invoke($"Rover VG mapping skipped: invalid Blend.buf size for stride {stride} ({blend.Length} bytes).");
                continue;
            }

            int changed = RemapBlend(blend, stride, composite);
            if (changed > 0)
            {
                BackupAndWrite(blendPath, blend);
                changedEntries += changed;
                log?.Invoke($"Rover VG mapping [{profile.CharacterName}]: {Path.GetFileName(blendPath)} changed {changed:N0} index byte(s).");
            }

            string stem = Path.GetFileNameWithoutExtension(blendPath);
            string suffix = stem.Contains('_') ? "_" + stem.Split('_').Last() : string.Empty;
            string forwardPath = Path.Combine(Path.GetDirectoryName(blendPath)!, "BlendRemapForward" + suffix + ".buf");
            if (File.Exists(forwardPath))
            {
                byte[] forward = File.ReadAllBytes(forwardPath);
                int forwardChanges = RemapForward(forward, composite);
                if (forwardChanges > 0)
                {
                    BackupAndWrite(forwardPath, forward);
                    changedEntries += forwardChanges;
                    log?.Invoke($"Rover VG mapping [{profile.CharacterName}]: {Path.GetFileName(forwardPath)} changed {forwardChanges:N0} forward-map entry/entries.");
                }
            }
        }

        if (selectedRules > 0)
            log?.Invoke($"Rover VG mapping [{profile.CharacterName}]: {selectedRules} profile rule(s) selected, {composite.Count} effective group mapping(s).");
        return changedEntries;
    }

    private static Dictionary<byte, ushort> ParseComponentVgOffsets(string ini)
    {
        var offsets = new Dictionary<byte, ushort>();
        byte? current = null;
        foreach (string line in ini.Split('\n'))
        {
            string trimmed = line.Trim();
            if (trimmed.StartsWith('['))
            {
                var m = Component.Match(trimmed);
                current = m.Success && byte.TryParse(m.Groups["id"].Value, out byte id) ? id : null;
                continue;
            }
            if (current is null || trimmed.StartsWith(';')) continue;
            int equals = trimmed.IndexOf('=');
            if (equals < 0) continue;
            string key = trimmed[..equals].Trim();
            if (!key.EndsWith("vg_offset", StringComparison.OrdinalIgnoreCase)) continue;
            string value = trimmed[(equals + 1)..].Split(';', 2)[0].Trim();
            if (ushort.TryParse(value, out ushort offset))
                offsets[current.Value] = offset;
        }
        return offsets;
    }

    private static Dictionary<ushort, ushort> BuildEffectiveMap(
        RoverVertexGroupRule rule,
        IReadOnlyDictionary<byte, ushort> componentOffsets,
        Action<string>? log)
    {
        var result = new Dictionary<ushort, ushort>();
        if (rule.ComponentMappings.Count > 0)
        {
            foreach (var component in rule.ComponentMappings)
            {
                if (!componentOffsets.TryGetValue((byte)component.ComponentIndex, out ushort offset))
                {
                    log?.Invoke($"Rover VG mapping: component {component.ComponentIndex} has no vg_offset; its local mapping was skipped.");
                    continue;
                }
                foreach (var (oldLocal, newLocal) in ParseMap(component.MappingText))
                    result[(ushort)(oldLocal + offset)] = (ushort)(newLocal + offset);
            }
            return result;
        }

        foreach (var pair in ParseMap(rule.GlobalMappingText))
            result[pair.Key] = pair.Value;
        return result;
    }

    private static Dictionary<ushort, ushort> ParseMap(string text)
    {
        var result = new Dictionary<ushort, ushort>();
        foreach (string item in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] pair = item.Split(':', 2);
            if (pair.Length == 2 &&
                ushort.TryParse(pair[0], out ushort oldValue) &&
                ushort.TryParse(pair[1], out ushort newValue))
                result[oldValue] = newValue;
        }
        return result;
    }

    private static void Compose(Dictionary<ushort, ushort> composite, Dictionary<ushort, ushort> step)
    {
        foreach (ushort key in composite.Keys.ToArray())
            if (step.TryGetValue(composite[key], out ushort chained))
                composite[key] = chained;
        foreach (var (source, target) in step)
            composite.TryAdd(source, target);
    }

    private static int RemapBlend(byte[] data, int stride, IReadOnlyDictionary<ushort, ushort> mapping)
    {
        int changed = 0;
        int indexBytes = stride / 2;
        for (int vertex = 0; vertex < data.Length / stride; vertex++)
        {
            int start = vertex * stride;
            for (int i = 0; i < indexBytes; i++)
            {
                byte oldValue = data[start + i];
                if (!mapping.TryGetValue(oldValue, out ushort newValue) || newValue > byte.MaxValue || newValue == oldValue)
                    continue;
                data[start + i] = (byte)newValue;
                changed++;
            }
        }
        return changed;
    }

    private static int RemapForward(byte[] data, IReadOnlyDictionary<ushort, ushort> mapping)
    {
        int changed = 0;
        int blockSize = ForwardBlockEntries * 2;
        for (int block = 0; block < data.Length / blockSize; block++)
        {
            int start = block * blockSize;
            for (int i = 0; i < ForwardBlockEntries; i++)
            {
                int offset = start + i * 2;
                ushort oldValue = BitConverter.ToUInt16(data, offset);
                if (!mapping.TryGetValue(oldValue, out ushort newValue) || newValue == oldValue)
                    continue;
                BitConverter.GetBytes(newValue).CopyTo(data, offset);
                changed++;
            }
        }
        return changed;
    }

    private static void BackupAndWrite(string path, byte[] bytes)
    {
        string backup = BackupManager.CreateBackupPath(path, BackupType.VertexGroupFix);
        BackupManager.CreateBackupAndRegister(path, backup);
        File.WriteAllBytes(path, bytes);
    }
}
