// Adapted from Moonholder Wuwa Mod Fixer v3.8.0 stride.rs and config.yml.
// Original Author: Moonholder
// Original Project: https://github.com/Moonholder/Wuwa_Mod_Fixer
// Original License: GNU General Public License v3.0

using System.Text.RegularExpressions;
using WuWa_MOD_WojuFixer.Core.RoverFix.Configuration;

namespace WuWa_MOD_WojuFixer.Core.RoverFix;

/// <summary>
/// Expands legacy 8-byte Blend.buf records to the 16-byte WWMI layout for
/// the exact Rover profiles and trigger hashes declared by Moonholder.
/// </summary>
public static class RoverStrideFixer
{
    private static readonly IReadOnlyDictionary<RoverProfileId, IReadOnlySet<string>> Triggers =
        new Dictionary<RoverProfileId, IReadOnlySet<string>>
        {
            [RoverProfileId.RoverMale] = Set("d53c2cc7","c9db8418","e18ca2cc","b22dacf9","a4be44e5","f8375eb4"),
            [RoverProfileId.MRoverSkin1] = Set(),
            [RoverProfileId.RoverFemale] = Set("be84b775","e8b5a730","3533a957","bd26f515","06482222","ac681fc1"),
            [RoverProfileId.FRoverSkin1] = Set()
        };

    private static readonly Regex Section = new(
        @"(?ims)^\[(?<name>[^\]\r\n]+)\]\s*\r?\n(?<body>.*?)(?=^\s*\[[^\]\r\n]+\]\s*(?:\r?$)|\z)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Filename = new(
        @"(?im)^\s*filename\s*=\s*[""]?(?<file>[^"";\r\n]+?\.buf)[""]?\s*(?:;.*)?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Stride = new(
        @"(?im)^\s*stride\s*=\s*(?<stride>\d+)\s*(?:;.*)?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public sealed record Result(bool Changed, int BuffersExpanded, int RecordsExpanded);

    public static Result Apply(string baseDirectory, string ini, RoverProfileDefinition profile, Action<string>? log = null)
    {
        if (!Triggers.TryGetValue(profile.Id, out var triggers) || triggers.Count == 0)
            return new(false, 0, 0);

        var hashes = Regex.Matches(ini, @"(?im)^\s*hash\s*=\s*(?<hash>[0-9a-f]{8})")
            .Select(m => m.Groups["hash"].Value);
        if (!triggers.Overlaps(hashes))
            return new(false, 0, 0);

        int buffers = 0, records = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match section in Section.Matches(ini))
        {
            var name = section.Groups["name"].Value.Trim();
            if (!name.StartsWith("Resource", StringComparison.OrdinalIgnoreCase) ||
                !name.Contains("BlendBuffer", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Override", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("RW", StringComparison.OrdinalIgnoreCase))
                continue;

            var strideMatch = Stride.Match(section.Groups["body"].Value);
            var fileMatch = Filename.Match(section.Groups["body"].Value);
            if (!strideMatch.Success || !fileMatch.Success ||
                strideMatch.Groups["stride"].Value != "8")
                continue;

            string relative = fileMatch.Groups["file"].Value.Trim().Trim('"');
            string fullPath = Path.GetFullPath(Path.Combine(baseDirectory, relative));
            if (!seen.Add(fullPath) || !File.Exists(fullPath))
                continue;

            byte[] source = File.ReadAllBytes(fullPath);
            if (source.Length % 8 != 0)
            {
                log?.Invoke($"Rover stride fix skipped: {Path.GetFileName(fullPath)} has invalid 8-byte record length.");
                continue;
            }

            byte[] expanded = new byte[checked(source.Length * 2)];
            int count = source.Length / 8;
            for (int i = 0; i < count; i++)
            {
                int src = i * 8, dst = i * 16;
                Buffer.BlockCopy(source, src, expanded, dst, 4);
                Buffer.BlockCopy(source, src + 4, expanded, dst + 8, 4);
            }

            string backup = BackupManager.CreateBackupPath(fullPath, BackupType.VertexGroupFix);
            BackupManager.CreateBackupAndRegister(fullPath, backup);
            File.WriteAllBytes(fullPath, expanded);
            buffers++;
            records += count;
            log?.Invoke($"Rover stride fix: expanded {Path.GetFileName(fullPath)} from stride 8 to 16 ({count:N0} records).");
        }
        return new(buffers > 0, buffers, records);
    }

    private static IReadOnlySet<string> Set(params string[] values) =>
        new HashSet<string>(values, StringComparer.OrdinalIgnoreCase);
}
