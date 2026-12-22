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

        // Apply Moonholder's exact line rules independently for this outfit profile.
        result = ApplyProfileLineRules(result, profile, changes);

        return (result, changes.Count > 0 || !string.Equals(result, ini, StringComparison.Ordinal), changes);
    }

    private static string ApplyProfileLineRules(string ini, RoverProfileDefinition profile, List<string> changes)
    {
        if (!RoverIniProfileRules.All.TryGetValue(profile.Id, out var rules) || rules.Count == 0)
            return ini;

        var lines = ini.Split('\n');
        bool changed = false;
        foreach (var rule in rules)
        {
            foreach (int index in Enumerable.Range(0, lines.Length))
            {
                string line = lines[index];
                if (line.TrimStart().StartsWith(';') ||
                    !line.TrimStart().StartsWith(rule.LinePrefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                int equals = line.IndexOf('=');
                if (equals < 0) continue;
                int valueStart = equals + 1;
                while (valueStart < line.Length && char.IsWhiteSpace(line[valueStart])) valueStart++;
                int valueEnd = valueStart;
                while (valueEnd < line.Length && !char.IsWhiteSpace(line[valueEnd]) && line[valueEnd] != ';') valueEnd++;
                string current = line[valueStart..valueEnd];

                var replacement = rule.Replacements.FirstOrDefault(r =>
                    r.OldValues.Count == 0 || r.OldValues.Contains(current, StringComparer.Ordinal));
                if (replacement is null) continue;
                if (string.Equals(current, replacement.NewValue, StringComparison.Ordinal)) continue;

                lines[index] = line[..valueStart] + replacement.NewValue + line[valueEnd..];
                changes.Add($"[{profile.CharacterName}] {rule.LinePrefix}: {current} -> {replacement.NewValue}");
                changed = true;
            }
        }

        return changed ? string.Join("\n", lines) : ini;
    }
}
