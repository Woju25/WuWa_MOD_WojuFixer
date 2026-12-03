// Adapted from Moonholder Wuwa Mod Fixer v3.8.0.
// Original Author: Moonholder
// Original Project: https://github.com/Moonholder/Wuwa_Mod_Fixer
// Original License: GNU General Public License v3.0
// C# port for Woju MOD Fixer. Preserve this notice when redistributing.

using System.Globalization;
using System.Text.RegularExpressions;
using WuWa_MOD_WojuFixer.Core.RoverFix.Configuration;

namespace WuWa_MOD_WojuFixer.Core.RoverFix;

public sealed record RoverIniUpdateResult(string Text,bool Changed,IReadOnlyList<string> Changes);

/// <summary>Applies profile-scoped ShapeKey constants and custom array settings to a mod INI.</summary>
public static class RoverIniIntegration
{
    public static RoverIniUpdateResult Apply(string ini,RoverProfileDefinition profile,uint batch0VertexCount,uint batch1VertexCount,bool hasBatch1)
    {
        ArgumentNullException.ThrowIfNull(ini);ArgumentNullException.ThrowIfNull(profile);
        string text=ini;var changes=new List<string>();
        text=ReplaceArrayValue(text,profile.CustomValuesArray,out bool arrayChanged);if(arrayChanged)changes.Add("ResourceCustomShapeKeyValuesRW array length");
        var constants=Regex.Match(text,@"(?im)^\s*\[Constants\]\s*$");
        if(!constants.Success){text="[Constants]"+Environment.NewLine+text;constants=Regex.Match(text,@"(?im)^\s*\[Constants\]\s*$");}
        int start=constants.Index+constants.Length;int next=Regex.Match(text[(start)..],@"(?im)^\s*\[[^\]]+\]").Success?start+Regex.Match(text[(start)..],@"(?im)^\s*\[[^\]]+\]").Index:text.Length;
        string section=text[start..next];
        Set("$shapekey_vertex_offset_batch0","0");Set("$shapekey_vertex_count_batch0",batch0VertexCount.ToString(CultureInfo.InvariantCulture));Set("$shapekey_vertex_offset_batch1",batch0VertexCount.ToString(CultureInfo.InvariantCulture));Set("$shapekey_vertex_count_batch1",hasBatch1?batch1VertexCount.ToString(CultureInfo.InvariantCulture):"0");
        text=text[..start]+section+text[next..];
        return new(text,changes.Count>0||!string.Equals(ini,text,StringComparison.Ordinal),changes);
        void Set(string key,string value){var m=Regex.Match(section,@"(?im)^\s*"+Regex.Escape(key)+@"\s*=\s*([^;\r\n]*)");if(m.Success){if(m.Groups[1].Value.Trim()!=value){section=section.Remove(m.Groups[1].Index-start,m.Groups[1].Length).Insert(m.Groups[1].Index-start,value);changes.Add(key);}}else{section+=Environment.NewLine+key+" = "+value;changes.Add(key);}}
    }
    private static string ReplaceArrayValue(string text,int value,out bool changed)
    {
        changed=false;var match=Regex.Match(text,@"(?im)^(\s*\$\w*array\w*\s*=\s*)(\d+)(\s*(?:;.*)?)$");if(!match.Success)return text;
        if(match.Groups[2].Value==value.ToString(CultureInfo.InvariantCulture))return text;changed=true;return text[..match.Groups[2].Index]+value.ToString(CultureInfo.InvariantCulture)+text[(match.Groups[2].Index+match.Groups[2].Length)..];
    }
}
