// Adapted from Moonholder Wuwa Mod Fixer v3.8.0 config.yml and shapekey/mod.rs.
// Original Author: Moonholder
// Original Project: https://github.com/Moonholder/Wuwa_Mod_Fixer
// Original License: GNU General Public License v3.0

using System.Globalization;
using System.Text.RegularExpressions;
using WuWa_MOD_WojuFixer.Core.RoverFix.Configuration;

namespace WuWa_MOD_WojuFixer.Core.RoverFix;

public sealed record RoverIniUpdateResult(string Text, bool Changed, IReadOnlyList<string> Changes);

/// <summary>Applies exact Rover ShapeKey section rewrites and runtime constants.</summary>
public static class RoverIniIntegration
{
    public static RoverIniUpdateResult Apply(
        string ini,
        RoverProfileDefinition profile,
        uint batch0VertexCount,
        uint batch1VertexCount,
        bool hasBatch1)
    {
        ArgumentNullException.ThrowIfNull(ini);
        ArgumentNullException.ThrowIfNull(profile);

        string text = ini;
        var changes = new List<string>();

        text = ReplaceArrayValue(text, profile.CustomValuesArray, out bool arrayChanged);
        if (arrayChanged) changes.Add("ResourceCustomShapeKeyValuesRW array length");

        var metadata = RoverBatchMetadataRegistry.Get(profile.Id);
        text = RewriteSection(text, "CommandListSetupShapeKeys", BuildSetupSection(metadata), changes);
        text = RewriteSection(text, "CommandListLoadShapeKeys", BuildLoadSection(metadata), changes);

        var constants = Regex.Match(text, @"(?im)^\s*\[Constants\]\s*$");
        if (!constants.Success)
        {
            text = "[Constants]" + Environment.NewLine + text;
            constants = Regex.Match(text, @"(?im)^\s*\[Constants\]\s*$");
        }

        int start = constants.Index + constants.Length;
        var next = Regex.Match(text[start..], @"(?im)^\s*\[[^\]]+\]");
        int end = next.Success ? start + next.Index : text.Length;
        string section = text[start..end];

        Set("$shapekey_vertex_offset_batch0", "0");
        Set("$shapekey_vertex_count_batch0", batch0VertexCount.ToString(CultureInfo.InvariantCulture));
        Set("$shapekey_vertex_offset_batch1", batch0VertexCount.ToString(CultureInfo.InvariantCulture));
        Set("$shapekey_vertex_count_batch1", hasBatch1
            ? batch1VertexCount.ToString(CultureInfo.InvariantCulture)
            : "0");

        text = text[..start] + section + text[end..];
        return new RoverIniUpdateResult(text, changes.Count > 0 || !string.Equals(ini, text, StringComparison.Ordinal), changes);

        void Set(string key, string value)
        {
            var match = Regex.Match(section, @"(?im)^\s*" + Regex.Escape(key) + @"\s*=\s*([^;\r\n]*)");
            if (match.Success)
            {
                if (match.Groups[1].Value.Trim() == value) return;
                section = section.Remove(match.Groups[1].Index, match.Groups[1].Length)
                    .Insert(match.Groups[1].Index, value);
                changes.Add(key);
            }
            else
            {
                section += Environment.NewLine + key + " = " + value;
                changes.Add(key);
            }
        }
    }

    private static string BuildSetupSection(RoverBatchMetadata metadata) =>
        $@"[CommandListSetupShapeKeysBatch]
$\\WWMIv1\\shapekey_checksum_batch0 = {metadata.Checksum0}
$\\WWMIv1\\shapekey_vertex_offset_original_batch0 = 0
$\\WWMIv1\\shapekey_vertex_offset_custom_batch0 = $shapekey_vertex_offset_batch0
$\\WWMIv1\\shapekey_checksum_batch1 = {metadata.Checksum1}
$\\WWMIv1\\shapekey_vertex_offset_original_batch1 = {metadata.VertexOffset1}
$\\WWMIv1\\shapekey_vertex_offset_custom_batch1 = $shapekey_vertex_offset_batch1
cs-t33 = ResourceShapeKeyOffsetBuffer
cs-u5 = ResourceCustomShapeKeyValuesRW
cs-u6 = ResourceShapeKeyCBRW
run = CustomShader\\WWMIv1\\ShapeKeyBatchOverrider";

    private static string BuildLoadSection(RoverBatchMetadata metadata) =>
        $@"[CommandListLoadShapeKeysBatch]
$\\WWMIv1\\shapekey_dispatch_size_y_original_batch0 = {metadata.DispatchY0}
$\\WWMIv1\\shapekey_vertex_count_batch0 = $shapekey_vertex_count_batch0
$\\WWMIv1\\shapekey_dispatch_size_y_original_batch1 = {metadata.DispatchY1}
$\\WWMIv1\\shapekey_vertex_count_batch1 = $shapekey_vertex_count_batch1
cs-t0 = ResourceShapeKeyVertexIdBuffer
cs-t1 = ResourceShapeKeyVertexOffsetBuffer
cs-u6 = ResourceShapeKeyCBRW
run = CommandList\\WWMIv1\\LoadShapeKeysBatch";

    private static string RewriteSection(string text, string oldName, string replacement, List<string> changes)
    {
        var pattern = new Regex(
            @"(?ims)^\s*\[" + Regex.Escape(oldName) + @"(?:Batch)?[^\]]*\]\s*\r?\n.*?(?=^\s*\[[^\]]+\]\s*(?:\r?$)|\z)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);
        var match = pattern.Match(text);
        if (!match.Success) return text;
        if (string.Equals(match.Value.Trim(), replacement, StringComparison.Ordinal)) return text;
        changes.Add($"Rewrote [{oldName}] to batch-aware WWMI commands");
        return text[..match.Index] + replacement + Environment.NewLine + text[(match.Index + match.Length)..];
    }

    private static string ReplaceArrayValue(string text, int value, out bool changed)
    {
        changed = false;
        var header = Regex.Match(text, @"(?im)^\s*\[ResourceCustomShapeKeyValuesRW\]\s*$");
        if (!header.Success) return text;

        int start = header.Index + header.Length;
        var next = Regex.Match(text[start..], @"(?im)^\s*\[[^\]]+\]");
        int end = next.Success ? start + next.Index : text.Length;
        string section = text[start..end];
        var match = Regex.Match(section, @"(?im)^(\s*array\s*=\s*)(\d+)");
        if (!match.Success || match.Groups[2].Value == value.ToString(CultureInfo.InvariantCulture))
            return text;

        changed = true;
        section = section[..match.Groups[2].Index] + value.ToString(CultureInfo.InvariantCulture) +
                  section[(match.Groups[2].Index + match.Groups[2].Length)..];
        return text[..start] + section + text[end..];
    }
}
