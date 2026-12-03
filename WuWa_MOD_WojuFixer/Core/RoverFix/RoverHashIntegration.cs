// Adapted from Moonholder Wuwa Mod Fixer v3.8.0 config.yml.
// Original Author: Moonholder
// Original Project: https://github.com/Moonholder/Wuwa_Mod_Fixer
// Original License: GNU General Public License v3.0

using System.Text;
using System.Text.RegularExpressions;
using WuWa_MOD_WojuFixer.Core.RoverFix.Configuration;

namespace WuWa_MOD_WojuFixer.Core.RoverFix;

/// <summary>
/// Applies profile-declared mesh hash migrations only inside component draw sections.
/// Texture override hashes are deliberately left untouched.
/// </summary>
public static class RoverHashIntegration
{
    private static readonly Regex SectionHeader = new(
        @"(?m)^\s*\[(?<name>[^\]]+)\]\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex HashAssignment = new(
        @"(?im)^(?<prefix>\s*hash\s*=\s*)(?<hash>[0-9a-f]{8})(?<suffix>\s*(?:;.*)?)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ComponentSection = new(
        @"^TextureOverrideComponent\d+$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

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
                if (!string.IsNullOrWhiteSpace(oldHash) && !string.IsNullOrWhiteSpace(rule.NewHash))
                    map[oldHash] = rule.NewHash;
            }
        }

        var changes = new List<string>();
        var updated = new StringBuilder(ini);
        var headers = SectionHeader.Matches(ini).Cast<Match>().ToArray();

        for (var i = 0; i < headers.Length; i++)
        {
            var sectionName = headers[i].Groups["name"].Value.Trim();
            if (!ComponentSection.IsMatch(sectionName))
                continue;

            var sectionStart = headers[i].Index + headers[i].Length;
            var sectionEnd = i + 1 < headers.Length ? headers[i + 1].Index : ini.Length;
            var section = ini.Substring(sectionStart, sectionEnd - sectionStart);

            var rewritten = HashAssignment.Replace(section, match =>
            {
                var oldHash = match.Groups["hash"].Value;
                if (!map.TryGetValue(oldHash, out var newHash) ||
                    string.Equals(oldHash, newHash, StringComparison.OrdinalIgnoreCase))
                    return match.Value;

                changes.Add($"[{sectionName}] {oldHash} -> {newHash}");
                return match.Groups["prefix"].Value + newHash + match.Groups["suffix"].Value;
            });

            if (!string.Equals(section, rewritten, StringComparison.Ordinal))
                updated.Remove(sectionStart, section.Length).Insert(sectionStart, rewritten);
        }

        var result = updated.ToString();
        return (result, changes.Count > 0, changes);
    }
}
