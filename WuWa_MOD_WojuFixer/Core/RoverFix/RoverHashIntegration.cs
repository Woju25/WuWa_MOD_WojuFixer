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

        // Moonholder v3.5+ Rover mesh migration rules. These update the old
        // draw-range and VG metadata so the converted mod targets the current
        // Rover mesh layout, in addition to replacing the component hash.
        if (profile.Id == RoverProfileId.RoverMale)
            result = ApplyRoverMaleMeshRules(result, changes);

        return (result, changes.Count > 0 || !string.Equals(result, ini, StringComparison.Ordinal), changes);
    }

    private sealed record LineReplacement(string[] OldValues, string NewValue);

    private static string ApplyRoverMaleMeshRules(string ini, List<string> changes)
    {
        var rules = new Dictionary<string, LineReplacement[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["match_first_index"] =
            [
                new(["42495", "52713"], "20601"),
                new(["52533", "67467"], "35355"),
                new(["102237", "120789"], "90684"),
                new(["140157", "172107"], "143136"),
                new(["141693", "173643"], "144672")
            ],
            ["match_index_count"] =
            [
                new(["42495", "52713"], "20601"),
                new(["10038"], "14754"),
                new(["49704", "53322"], "55329"),
                new(["37920", "51318"], "52452")
            ],
            ["$\\WWMIv1\\vg_offset"] =
            [
                new(["46"], "23"),
                new(["47"], "24"),
                new(["124"], "101"),
                new(["158"], "135"),
                new(["159"], "136")
            ],
            ["$\\WWMIv1\\vg_count"] =
            [
                new(["46"], "23")
            ]
        };

        var consumed = rules.ToDictionary(
            pair => pair.Key,
            pair => new bool[pair.Value.Length],
            StringComparer.OrdinalIgnoreCase);
        var lines = ini.Split('\n');
        bool changed = false;

        for (int lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            var line = lines[lineIndex];
            if (line.TrimStart().StartsWith(';')) continue;
            int equals = line.IndexOf('=');
            if (equals < 0) continue;

            string key = line[..equals].Trim();
            if (!rules.TryGetValue(key, out var replacements)) continue;

            string rawValue = line[(equals + 1)..].Split(';', 2)[0].Trim();
            if (rawValue.Length == 0) continue;

            for (int i = 0; i < replacements.Length; i++)
            {
                if (consumed[key][i]) continue;
                var replacement = replacements[i];
                bool oldMatch = replacement.OldValues.Contains(rawValue, StringComparer.Ordinal);
                bool alreadyNew = string.Equals(rawValue, replacement.NewValue, StringComparison.Ordinal);
                if (!oldMatch && !alreadyNew) continue;

                consumed[key][i] = true;
                if (oldMatch)
                {
                    int valueStart = equals + 1;
                    while (valueStart < line.Length && char.IsWhiteSpace(line[valueStart])) valueStart++;
                    int valueEnd = valueStart;
                    while (valueEnd < line.Length && !char.IsWhiteSpace(line[valueEnd]) && line[valueEnd] != ';') valueEnd++;
                    lines[lineIndex] = line[..valueStart] + replacement.NewValue + line[valueEnd..];
                    changes.Add($"Rover mesh rule: {key} {rawValue} -> {replacement.NewValue}");
                    changed = true;
                }
                break;
            }
        }

        return changed ? string.Join("\n", lines) : ini;
    }
}
