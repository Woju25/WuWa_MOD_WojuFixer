// Adapted from Moonholder Wuwa Mod Fixer v3.8.0 config.yml.
 // Original Author: Moonholder
 // Original Project: https://github.com/Moonholder/Wuwa_Mod_Fixer
 // Original License: GNU General Public License v3.0
 // Applies only profile-declared mesh hash migrations; no substring replacement.

using System.Text.RegularExpressions;
using WuWa_MOD_WojuFixer.Core.RoverFix.Configuration;

namespace WuWa_MOD_WojuFixer.Core.RoverFix;

/// <summary>
/// Applies the exact old-to-new main mesh hash mappings declared for one Rover profile.
/// Only INI hash assignment values are changed; arbitrary text and numeric values are untouched.
/// </summary>
public static class RoverHashIntegration
{
    private static readonly Regex HashAssignment = new(
        @"(?im)^(?<prefix>\s*hash\s*=\s*)(?<hash>[0-9a-f]{8})(?<suffix>\s*(?:;.*)?)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static (string Text, bool Changed, IReadOnlyList<string> Changes) Apply(
        string ini,
        RoverProfileDefinition profile)
    {
        ArgumentNullException.ThrowIfNull(ini);
        ArgumentNullException.ThrowIfNull(profile);

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in profile.MainHashReplacements)
        {
            foreach (var oldHash in rule.OldHashes)
            {
                if (string.IsNullOrWhiteSpace(oldHash) || string.IsNullOrWhiteSpace(rule.NewHash))
                    continue;
                map[oldHash] = rule.NewHash;
            }
        }

        var changes = new List<string>();
        var updated = HashAssignment.Replace(ini, match =>
        {
            var oldHash = match.Groups["hash"].Value;
            if (!map.TryGetValue(oldHash, out var newHash) ||
                string.Equals(oldHash, newHash, StringComparison.OrdinalIgnoreCase))
                return match.Value;

            changes.Add($"{oldHash} -> {newHash}");
            return match.Groups["prefix"].Value + newHash + match.Groups["suffix"].Value;
        });

        return (updated, changes.Count > 0, changes);
    }
}
