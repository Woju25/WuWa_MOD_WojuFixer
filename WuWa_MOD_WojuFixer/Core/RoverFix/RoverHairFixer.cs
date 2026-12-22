// Adapted from Moonholder Wuwa Mod Fixer v3.8.0.
// Original Author: Moonholder
// Original Project: https://github.com/Moonholder/Wuwa_Mod_Fixer
// Original License: GNU General Public License v3.0
// C# port for Woju MOD Fixer. Preserve this notice when redistributing.

using System.Text;
using System.Text.RegularExpressions;
using WuWa_MOD_WojuFixer.Core.RoverFix.Configuration;

namespace WuWa_MOD_WojuFixer.Core.RoverFix;

public sealed record RoverHairSplitOptions(string MatchFirstIndex,string MatchIndexCount,int VertexGroupOffset,int VertexGroupCount,string TargetSection="TextureOverrideComponent6");
public sealed record RoverHairSplitResult(string UpdatedIni,bool Changed,string? Reason);

/// <summary>Conservative port of Moonholder's Rover hair component split.</summary>
public static class RoverHairFixer
{
    public static RoverHairSplitOptions? GetDefaultOptions(string characterName) =>
        characterName.Equals("RoverMale",StringComparison.OrdinalIgnoreCase)
            ? new RoverHairSplitOptions("144738","32112",139,24)
            : null;

    public static RoverHairSplitOptions? GetDefaultOptions(RoverProfileDefinition profile) =>
        profile.HairProfile is { } hair
            ? new RoverHairSplitOptions(hair.MatchFirstIndex, hair.MatchIndexCount,
                hair.VertexGroupOffset, hair.VertexGroupCount)
            : null;

    /// <summary>
    /// Hair texture fixes are gated by the exact hair trigger hashes from the source
    /// profile. Mesh hashes alone must not cause BC7 alpha rewriting.
    /// </summary>
    public static bool HasHairSplitTrigger(RoverProfileDefinition profile, IEnumerable<string> hashes)
    {
        if (profile.HairProfile is not { } hair || hair.TriggerHashes.Count == 0)
            return false;

        var candidates = new HashSet<string>(
            hashes.Where(h => !string.IsNullOrWhiteSpace(h)),
            StringComparer.OrdinalIgnoreCase);
        if (hair.TriggerHashes.Overlaps(candidates))
            return true;

        // Moonholder splits the old Male mesh even when the mod has no custom
        // hair diffuse texture; its main mesh hashes are also valid split triggers.
        return profile.MainHashReplacements.Any(rule =>
            candidates.Contains(rule.NewHash) || rule.OldHashes.Any(candidates.Contains));
    }

    public static bool HasHairTextureTrigger(RoverProfileDefinition profile, IEnumerable<string> hashes)
    {
        if (profile.HairProfile is not { } hair || hair.TriggerHashes.Count == 0)
            return false;

        var candidates = new HashSet<string>(
            hashes.Where(h => !string.IsNullOrWhiteSpace(h)),
            StringComparer.OrdinalIgnoreCase);
        return hair.TriggerHashes.Overlaps(candidates);
    }

    public static RoverHairSplitResult SplitComponent0(string ini,RoverHairSplitOptions options)
    {
        ArgumentNullException.ThrowIfNull(ini);ArgumentNullException.ThrowIfNull(options);
        if(string.IsNullOrWhiteSpace(options.MatchFirstIndex)||string.IsNullOrWhiteSpace(options.MatchIndexCount))return new(ini,false,"Hair split indices are not configured.");
        var sections=SplitSections(ini);int source=sections.FindIndex(s=>Header(s).Equals("TextureOverrideComponent0",StringComparison.OrdinalIgnoreCase));
        if(source<0)return new(ini,false,"TextureOverrideComponent0 was not found.");
        if(sections.Any(s=>Header(s).Equals(options.TargetSection,StringComparison.OrdinalIgnoreCase)))return new(ini,false,"Target hair component already exists.");
        string[] lines=sections[source].Replace("$merge_status_id_0","$merge_status_id_6",StringComparison.OrdinalIgnoreCase).Split('\n').Skip(1).ToArray();
        bool merge=sections[source].Contains("$merge_status_id_0",StringComparison.OrdinalIgnoreCase);
        var output=new List<string>();bool inserted=false;
        foreach(string raw in lines)
        {
            string line=raw.TrimEnd('\r');
            if(Regex.IsMatch(line,@"^\s*match_first_index\s*=",RegexOptions.IgnoreCase))line=Regex.Replace(line,@"(match_first_index\s*=\s*).*$", "$1"+options.MatchFirstIndex,RegexOptions.IgnoreCase);
            if(Regex.IsMatch(line,@"^\s*match_index_count\s*=",RegexOptions.IgnoreCase))line=Regex.Replace(line,@"(match_index_count\s*=\s*).*$", "$1"+options.MatchIndexCount,RegexOptions.IgnoreCase);
            if(Regex.IsMatch(line,@"^\s*vg_offset\s*=",RegexOptions.IgnoreCase))line=Regex.Replace(line,@"(vg_offset\s*=\s*).*$", "$1"+options.VertexGroupOffset,RegexOptions.IgnoreCase);
            if(Regex.IsMatch(line,@"^\s*vg_count\s*=",RegexOptions.IgnoreCase))line=Regex.Replace(line,@"(vg_count\s*=\s*).*$", "$1"+options.VertexGroupCount,RegexOptions.IgnoreCase);
            output.Add(line);
        }
        // Moonholder v3.5 copies the Rover hair diffuse resource binding into
        // Component6 as ps-t1 when RabbitFX is not used.
        bool hasRabbitFx = sections[source].Contains(@"Resource\RabbitFX\Diffuse", StringComparison.OrdinalIgnoreCase);
        if (!hasRabbitFx && !output.Any(line => Regex.IsMatch(line, @"^\s*ps-t1\s*=", RegexOptions.IgnoreCase)))
        {
            var hairOverride = sections.FirstOrDefault(section =>
                Header(section).StartsWith("TextureOverride", StringComparison.OrdinalIgnoreCase) &&
                !Header(section).StartsWith("TextureOverrideComponent", StringComparison.OrdinalIgnoreCase) &&
                Regex.IsMatch(section, @"(?im)^\s*hash\s*=\s*(?:7de9f13a|e8349ade)\s*(?:;.*)?$"));
            if (hairOverride is not null)
            {
                var bindings = new List<string>();
                foreach (string raw in hairOverride.Split('\n').Skip(1))
                {
                    string trimmed = raw.Trim();
                    if (trimmed.StartsWith("if ", StringComparison.OrdinalIgnoreCase) ||
                        trimmed.StartsWith("else", StringComparison.OrdinalIgnoreCase) ||
                        trimmed.Equals("endif", StringComparison.OrdinalIgnoreCase))
                        bindings.Add(raw.TrimEnd('\r'));
                    else if (Regex.IsMatch(raw, @"^\s*this\s*=", RegexOptions.IgnoreCase))
                        bindings.Add(Regex.Replace(raw, @"(this\s*=)", "ps-t1 =", RegexOptions.IgnoreCase));
                }

                if (bindings.Any(line => Regex.IsMatch(line, @"^\s*ps-t1\s*=", RegexOptions.IgnoreCase)))
                {
                    int hairInsertAt = output.FindIndex(line => Regex.IsMatch(line, @"^\s*handling\s*=\s*skip", RegexOptions.IgnoreCase));
                    if (hairInsertAt >= 0) hairInsertAt++;
                    else hairInsertAt = output.Count;
                    output.InsertRange(hairInsertAt, bindings);
                }
            }
        }

        string body=string.Join(Environment.NewLine,output);
        string newSection="["+options.TargetSection+"]"+Environment.NewLine+body;
        if (merge)
        {
            int constants = sections.FindIndex(s => Header(s).Equals("Constants", StringComparison.OrdinalIgnoreCase));
            if (constants >= 0)
            {
                if (!Regex.IsMatch(sections[constants], @"(?im)^\s*global\s+\$merge_status_id_6\s*="))
                    sections[constants] += Environment.NewLine + "global $merge_status_id_6 = 0";
            }
            else
            {
                sections.Insert(0, "[Constants]" + Environment.NewLine + "global $merge_status_id_6 = 0");
            }

            int updateIndex = sections.FindIndex(s => Header(s).Equals("CommandListUpdateMergedSkeleton", StringComparison.OrdinalIgnoreCase));
            if (updateIndex >= 0 &&
                !Regex.IsMatch(sections[updateIndex], @"(?im)^\s*\$merge_status_id_6\s*="))
                sections[updateIndex] = sections[updateIndex].Replace(
                    "[CommandListUpdateMergedSkeleton]",
                    "[CommandListUpdateMergedSkeleton]" + Environment.NewLine + "    $merge_status_id_6 = 0",
                    StringComparison.OrdinalIgnoreCase);
        }
        int insertAt=sections.FindLastIndex(s=>Regex.IsMatch(Header(s),@"TextureOverrideComponent\d+",RegexOptions.IgnoreCase));
        sections.Insert(insertAt>=0?insertAt+1:sections.Count,newSection);
        return new(string.Join(Environment.NewLine+Environment.NewLine,sections),true,null);
    }

    private static List<string> SplitSections(string text)
    {
        var result=new List<string>();var current=new StringBuilder();
        foreach(string line in text.Replace("\r\n","\n").Split('\n'))
        {
            if(line.TrimStart().StartsWith('[')&&line.TrimEnd().EndsWith(']')&&current.Length>0){result.Add(current.ToString().TrimEnd());current.Clear();}
            if(current.Length>0)current.Append('\n');current.Append(line);
        }
        if(current.Length>0)result.Add(current.ToString().TrimEnd());return result;
    }
    private static string Header(string section)=>section.Split('\n',2)[0].Trim().Trim('[',']').Trim();
}
